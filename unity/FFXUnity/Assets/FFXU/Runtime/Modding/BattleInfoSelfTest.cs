// FFXU (lane B272, battle-info): live player self-test and cost benchmark for targeting statuses,
// enemy Overdrive gauges, reserve switch portrait weapons, and off-screen/hidden encounters HP bars.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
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
        private double _started, _phaseAt, _nextTap, _readySince = -1, _nextPowerup;
        private uint _lastUpdate, _tapAt;
        private bool _finish, _spedUp, _holdingUp, _aimedParty, _tookClassic;
        private string _pendingShot = "";
        private int _shotDelay;
        private int _buffActor = -1;
        private bool _castTried;
        private int _buffStage, _encStage;
        // the aeon duel's approach (--battle-info-duel --devsave=47)
        private bool _duel;
        private double _belgReadyAt, _nextJump, _nextTalk;

        // Cost benchmark recorders (Main Thread minus waits/sleeps, plus GC.Alloc)
        private double _costDuration;
        private double _costStart;
        private bool _costActive;
        private ProfilerRecorder _mainRec, _presentRec, _targetFpsRec, _gcRec, _gpuRec;
        private readonly List<double> _mainMs = new(1 << 15), _gpuMs = new(1 << 15);
        private long _gcTotal, _allocStart, _modBytes;
        private int _modFrames;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-battle-info") == null) return;
            new GameObject("BattleInfoSelfTest").AddComponent<BattleInfoSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-battle-info") ?? "all-dev").ToLowerInvariant();
            _duel = GameSettings.Flag("battle-info-duel");
            string dir = GameSettings.Arg("battle-info-shots") ?? "battle-info-shots";
            _shotDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_shotDir);
            _started = _phaseAt = Time.realtimeSinceStartupAsDouble;
            if (double.TryParse(GameSettings.Arg("battle-info-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out double secs) && secs > 0)
                _costDuration = secs;
            if (GameSettings.Flag("battle-info-enable-encounters"))
                EnableMod("encounters");
            // B522: --battle-info-enable-mods=id1,id2 switches bundled mods on for this run (cheat mods
            // included: the setting records the choice for the run's own data folder only).
            if (GameSettings.Arg("battle-info-enable-mods") is { Length: > 0 } ids)
                foreach (var id in ids.Split(','))
                    if (id.Trim().Length > 0) EnableMod(id.Trim());
        }

        private static void EnableMod(string id)
        {
            var cur = UserSettings.Current;
            if (Array.IndexOf(cur.EnabledMods, id) >= 0) return;
            var next = new string[cur.EnabledMods.Length + 1];
            Array.Copy(cur.EnabledMods, next, cur.EnabledMods.Length);
            next[next.Length - 1] = id;
            cur.EnabledMods = next;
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
            if (_gpuRec.Valid) _gpuRec.Dispose();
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
                case "not-target": TickNotTarget(host, s, now); break;
                case "urn-hit": TickNotTarget(host, s, now); break; // --urn-hit-attack jumps to TickUrnHit at phase 10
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
            if (_duel)
            {
                if (s.World.Map != 0x4b)
                {
                    foreach (string r in RequestAnswers.Take(host.Game!.RequestResults))
                        Debug.Log("ffx battle-info: jump result: " + r);
                    if (!FieldReady(s, now)) { _belgReadyAt = 0; return false; }
                    if (_belgReadyAt == 0) _belgReadyAt = now;
                    if (now - _belgReadyAt >= 2.5 && now >= _nextJump)
                    {
                        _nextJump = now + 4.0;
                        bool ok = host.Game!.RequestMapJump(0x4b, 0);
                        Debug.Log($"ffx battle-info: RequestMapJump(0x4b, 0) -> {ok} ({host.Game.LastError})");
                    }
                    return false;
                }
                if (!_spedUp) { _spedUp = true; host.Game!.SetSpeed(4.0); }
                if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.35); _belgReadyAt = 0; return false; }
                if (!WarpWait.IsReady(host, 0x4b, requireControl: true) || !FieldReady(s, now)) { _belgReadyAt = 0; return false; }
                if (_belgReadyAt == 0) _belgReadyAt = now;
                if (now - _belgReadyAt >= 3.0 && now >= _nextTalk)
                {
                    _nextTalk = now + 6.0;
                    bool ok = host.Game!.PickupTestTalk(11);
                    Debug.Log($"ffx battle-info: PickupTestTalk(11) -> {ok} ({host.Game.LastError})");
                }
                return false;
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

        private double _aimOpenedAt = -1;
        private int _aimTarget = -1;
        private double _aimTargetAt;
        private void Go(int phase, double now) { _phase = phase; _phaseAt = now; _aimOpenedAt = -1; _aimTarget = -1; }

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
                    if (menu != null && menu.ReserveOpen) { Go(2, now); return; }
                    Tap(host, s, SwapMain, now, 0.35);
                    break;

                case 2: // verify reserve portraits have held weapon draws and shoot Remastered + Classic
                    if (now - _phaseAt < 1.2) return;
                    if (hud?.Portraits is { } portraits)
                    {
                        // review B272: every ready reserve portrait must draw its held weapon (the active party's
                        // portraits had theirs before this lane, so counting every cell proved nothing)
                        int reserve = 0, reserveWithGear = 0;
                        string missing = "";
                        for (int c = 0; c < BattlePortraits.Cells; c++)
                        {
                            if (!portraits.IsReadyReserve(c)) continue;
                            reserve++;
                            if (portraits.HeldDrawCount(c) > 0) reserveWithGear++;
                            else missing += " " + c;
                        }
                        // lane B284: the game loads no weapon actors for reserve members, so FFXU loads their worn gear
                        // (ReserveGearStage); every ready reserve portrait must draw it
                        if (reserve == 0 || reserveWithGear < reserve)
                        {
                            if (now - _phaseAt < 5.0) return;
                            Finish(false, $"reserve portraits without held weapon draws: {reserveWithGear}/{reserve} (slots{missing}) :: "
                                + $"{StateView3D.Instance?.DescribeReserveGear()} :: {portraits.Describe()}");
                            return;
                        }
                        Debug.Log($"ffx battle-info: reserve portraits ready, reserve cells with held weapons {reserveWithGear}/{reserve} :: {portraits.Describe()}");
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
                    if (menu != null && menu.ReserveOpen) { Tap(host, s, Cancel, now, 0.35); return; }
                    if (m.BattleWindow != 0 && m.BattleDepth == 0) { _tookClassic = false; Go(5, now); }
                    break;

                case 5: // cast a party buff (Nul*/Protect/Shell) from character 1's white magic, else Defend (BitDefend)
                    if (m.BattleWindow == 0 || v.ActingActor != BattleView.NoActor) return;
                    if (_buffStage == 0)
                    {
                        if (m.BattleCharacter == 1 && m.BattleDepth == 0)
                        {
                            // walk down to white magic (row 4 for character 1)
                            if (m.BattleCursor != 4) { Tap(host, s, Down, now, 0.28); return; }
                            if (Tap(host, s, Confirm, now, 0.35)) _buffStage = 1;
                            return;
                        }
                        if (!_castTried && m.BattleDepth == 0)
                        {
                            _buffActor = m.BattleCharacter;
                            if (Tap(host, s, Defend, now, 0.4))
                            {
                                Debug.Log($"ffx battle-info: applied Defend on battler {_buffActor}");
                                _castTried = true;
                                Go(6, now);
                            }
                        }
                        return;
                    }
                    if (_buffStage == 1)
                    {
                        if (m.BattleDepth == 0 || !v.List.Open) return;
                        int wantCell = -1;
                        var text = data.Text ?? ui.GameText;
                        if (text != null)
                        {
                            for (int i = 0; i < v.List.Count; i++)
                            {
                                var cell = v.List.Cells[i];
                                if (cell.Usable <= 0) continue;
                                string nm = text.Kernel(cell.Id) ?? "";
                                if (nm.IndexOf("Protect", StringComparison.OrdinalIgnoreCase) >= 0
                                    || nm.IndexOf("Shell", StringComparison.OrdinalIgnoreCase) >= 0
                                    || nm.IndexOf("Nul", StringComparison.OrdinalIgnoreCase) >= 0)
                                { wantCell = i; Debug.Log($"ffx battle-info: casting White Magic '{nm}' (cell {i})"); break; }
                            }
                        }
                        if (wantCell < 0)
                        {
                            if (Tap(host, s, Cancel, now, 0.3)) _buffStage = 2;
                            return;
                        }
                        if (v.List.Cursor != wantCell)
                        {
                            int cols = Math.Max(1, v.List.Columns);
                            int curR = v.List.Cursor / cols, curC = v.List.Cursor % cols;
                            int wR = wantCell / cols, wC = wantCell % cols;
                            int key = wC > curC ? Right : wC < curC ? Left : wR > curR ? Down : Up;
                            Tap(host, s, key, now, 0.25);
                            return;
                        }
                        if (Tap(host, s, Confirm, now, 0.35)) _buffStage = 3;
                        return;
                    }
                    if (_buffStage == 2)
                    {
                        if (m.BattleDepth > 0) { Tap(host, s, Cancel, now, 0.3); return; }
                        _buffActor = m.BattleCharacter;
                        if (Tap(host, s, Defend, now, 0.4)) { _castTried = true; Go(6, now); }
                        return;
                    }
                    if (_buffStage == 3)
                    {
                        if (m.BattleTarget.Open)
                        {
                            _buffActor = m.BattleTarget.Character;
                            if (Tap(host, s, Confirm, now, 0.35)) { _castTried = true; Go(6, now); }
                        }
                        else if (m.BattleDepth == 0)
                        {
                            _buffActor = 0;
                            _castTried = true;
                            Go(6, now);
                        }
                    }
                    break;

                case 6: // the others Defend (a second status beside the buff), then wait for character 1's next turn
                    if (m.BattleWindow != 0 && m.BattleDepth == 0 && v.ActingActor == BattleView.NoActor)
                    {
                        if (m.BattleCharacter != 1)
                        {
                            if (Tap(host, s, Defend, now, 0.4))
                            {
                                _buffActor = m.BattleCharacter;
                                Debug.Log($"ffx battle-info: Defend on char={m.BattleCharacter}");
                            }
                            return;
                        }
                        int buffed = -1;
                        for (int i = 0; i < v.BattlerCount; i++)
                        {
                            var bi = v.Battlers[i];
                            if (!bi.Monster && (bi.StatusMask & BattleStatuses.DisplayMask) != 0)
                            {
                                // Prefer a member with 2+ statuses (e.g. NulBlaze + Defend)
                                if (buffed < 0 || bi.Index == _buffActor) buffed = bi.Index;
                            }
                        }
                        if (buffed >= 0)
                        {
                            _buffActor = buffed;
                            Debug.Log($"ffx battle-info: character 1's turn, opening a heal on buffedActor={_buffActor} mask=0x{v.Find(_buffActor)!.StatusMask:x}");
                            Go(7, now);
                        }
                    }
                    break;

                case 7: // character 1's white magic (row 4), first spell (row 0): the target list opens on the party
                    if (!m.BattleTarget.Open)
                    {
                        if (m.BattleWindow != 0 && m.BattleDepth == 0)
                        {
                            if (m.BattleCursor != 4) { Tap(host, s, Down, now, 0.28); return; }
                            Tap(host, s, Confirm, now, 0.35);
                            return;
                        }
                        if (m.BattleDepth > 0 && v.List.Open)
                        {
                            // Walk back to cell 0 (Cure, single-target) since memory cursor stays on NulBlaze (cell 2)
                            if (v.List.Cursor != 0)
                            {
                                int cols = Math.Max(1, v.List.Columns);
                                int key = (v.List.Cursor % cols) > 0 ? Left : Up;
                                Tap(host, s, key, now, 0.25);
                                return;
                            }
                            Tap(host, s, Confirm, now, 0.35);
                            return;
                        }
                        return;
                    }
                    // review B272: the waits below count from when the target list opened, not from the phase's
                    // start (walking the menus used them up, so the check ran on the aim's first frame)
                    if (_aimOpenedAt < 0) _aimOpenedAt = now;
                    var targetInfo = v.Find(m.BattleTarget.Character);
                    if (targetInfo == null) return;
                    bool aimedWant = m.BattleTarget.Character == _buffActor
                        && (targetInfo.StatusMask & BattleStatuses.DisplayMask) != 0;
                    if (!aimedWant && now - _aimOpenedAt < 4.0)
                    {
                        Tap(host, s, Down, now, 0.3);
                        return;
                    }
                    if ((targetInfo.StatusMask & BattleStatuses.DisplayMask) == 0)
                    {
                        Tap(host, s, Down, now, 0.3);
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
                    // review B272: the UI needs frames to draw a newly aimed target; the search above may use up the
                    // 4 s, so the grace counts from the last time the aimed target changed
                    if (m.BattleTarget.Character != _aimTarget) { _aimTarget = m.BattleTarget.Character; _aimTargetAt = now; }
                    if (shownMask == 0 || rowMask == 0)
                    {
                        if (now - _aimOpenedAt < 4.0 || now - _aimTargetAt < 2.0) return;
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

        // ---- Mode 2: enemy-od (a boss's summoned aeon, or the aeon duel's) ------------------------------------------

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
                case 0: // fight at x4 until an enemy with LimitBar appears (--battle=41,0,0: the boss summons one)
                    if (odEnemy != null)
                    {
                        if (_spedUp) { _spedUp = false; host.Game!.SetSpeed(1.0); }
                        Debug.Log($"ffx battle-info: found enemy OD index={odEnemy.Index} limit={odEnemy.Limit}/{odEnemy.LimitMax}");
                        Go(1, now);
                        return;
                    }
                    if (!_spedUp) { _spedUp = true; host.Game!.SetSpeed(4.0); }
                    if (v.ActingActor != BattleView.NoActor) return;
                    if (m.BattleTarget.Open)
                    {
                        // aim at the boss: the living enemy with the most HP (no names; it summons the gauge's owner)
                        int bossIdx = -1, bossHp = -1;
                        foreach (var sb in s.Battlers)
                        {
                            if (sb.Index < BattlerInfo.FirstMonster || sb.Hp <= 0 || sb.MaxHp <= bossHp) continue;
                            bossHp = sb.MaxHp; bossIdx = sb.Index;
                        }
                        if (bossIdx >= 0 && m.BattleTarget.Character != bossIdx)
                            Tap(host, s, Down, now, 0.25);
                        else
                            Tap(host, s, Confirm, now, 0.3);
                    }
                    else if (m.BattleWindow != 0)
                    {
                        Tap(host, s, Confirm, now, 0.3);
                    }
                    break;

                case 1: // in the aeon duel, character 1 summons (row 1) first, then hits the rival aeon once so its gauge fills
                    if (odEnemy == null) return;
                    if (_duel && odEnemy.Limit == 0 && now - _phaseAt < 45.0)
                    {
                        // summon (character 1, row 1), then attack the rival aeon once so its gauge fills
                        if (v.ActingActor == BattleView.NoActor)
                        {
                            if (m.BattleTarget.Open) { Tap(host, s, Confirm, now, 0.3); return; }
                            if (m.BattleDepth > 0 && v.List.Open) { Tap(host, s, Confirm, now, 0.3); return; }
                            if (m.BattleDepth == 0 && m.BattleWindow != 0)
                            {
                                if (m.BattleCharacter == 1 && m.BattleCursor != 1) { Tap(host, s, Down, now, 0.25); return; }
                                Tap(host, s, Confirm, now, 0.3);
                            }
                        }
                        return;
                    }
                    if (m.BattleWindow == 0 || v.ActingActor != BattleView.NoActor) return;
                    if (now - _phaseAt < 1.0) return;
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
                    LiveLook.Set(true, "selftest");
                    Shot("enemy-od-classic", 8);
                    Go(4, now);
                    break;

                case 4:
                    LiveLook.Set(false, "selftest");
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

                case 1: // cast Wht Magic -> Cure so FFX's battle camera cuts to a party close-up (enemies hidden/off-screen!)
                    // Check every frame for a camera cut where >=1 enemy is off-screen or hidden by battle camera!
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
                    if (badShown > 0)
                    { Finish(false, $"leaked {badShown} encounters HP bar(s) for off-screen/hidden enemy"); return; }
                    if (hiddenOrOff > 0)
                    {
                        Debug.Log($"ffx battle-info: party-focused camera cut! hiddenOrOffEnemies={hiddenOrOff} leakedHpBars=0 totalModWindows={mr.WindowsShown}");
                        Shot("encounters-hidden", 1);
                        Go(2, now);
                        return;
                    }
                    // character 1 casts a heal (row 4, row 0, Confirm): the battle camera turns to the party
                    if (v.ActingActor == BattleView.NoActor)
                    {
                        if (m.BattleTarget.Open) { Tap(host, s, Confirm, now, 0.35); return; }
                        if (m.BattleDepth > 0 && v.List.Open) { Tap(host, s, Confirm, now, 0.35); return; }
                        if (m.BattleDepth == 0 && m.BattleWindow != 0)
                        {
                            if (m.BattleCharacter == 1 && m.BattleCursor != 4) { Tap(host, s, Down, now, 0.25); return; }
                            Tap(host, s, Confirm, now, 0.35);
                        }
                    }
                    break;

                case 2:
                    Finish(true, "encounters-hide PASS");
                    break;
            }
        }

        // ---- Mode 5: not-target (lane B292: no label, gauge or Lua row over an actor the game won't let you aim at) --

        private int _ntChecks, _ntHidden, _ntKept, _ntTriggerActor = -1, _ntTriggerCmd = -1, _ntLoggedDepth = -1;
        // B516 urn-hit mode: badge before/after one Attack on the badged urn (flag --urn-hit-attack)
        // B522 extends it: attack the badged urn repeatedly (up to 4 hits), logging the RIGHT badge slot and
        // the cursor's TARGET badge slot each pick, with a still per pick, until the badge clears or 4 hits land.
        private int _urnTarget = -1;
        private uint _urnSeenMask;
        private bool _urnAttacked, _urnLoggedMask;
        private int _urnHits;
        private readonly List<int> _urnHitSlots = new();
        private int _urnLoggedTargeted = -2;
        private bool _ntLoggedTargetPick;
        private double _ntNextWait;
        private uint _ntLastNumUpdate;
        private readonly List<int> _ntTargets = new(), _ntOtherTargets = new();

        private void TickNotTarget(GameHost host, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var v = data.View;
            var m = s.Menus;
            var mr = ModRuntime.Instance;
            if (!EnterBattle(host, s, now)) return;
            if (s.Update != _ntLastNumUpdate && s.Effects.Numbers.Count > 0)
            {
                _ntLastNumUpdate = s.Update;
                foreach (var n in s.Effects.Numbers)
                    if (n.Age <= 1 && n.Value > 0)
                        Debug.Log($"ffx battle-info: hit upd={s.Update} battler={n.Battler} val={n.Value} col={n.Colour} magic={s.Effects.Magic} acting={v.ActingActor} cmd=0x{v.ActingCommand:x4}");
            }
            if (now >= _ntNextWait)
            {
                _ntNextWait = now + 5.0;
                Debug.Log($"ffx battle-info: not-target waiting: mods={mr?.On} data={data.Available} inBattle={v.InBattle} " +
                          $"window={m.BattleWindow} depth={m.BattleDepth} acting={v.ActingActor} messages={s.Messages.Count} " +
                          $"battlers={v.BattlerCount} phase={_phase}");
            }
            if (mr == null || !mr.On || !data.Available || !v.InBattle) return;
            if (_phase >= 10)
            {
                TickUrnHit(host, s, now);
                return;
            }
            if (_phase >= 6)
            {
                TickNotTargetTrigger(host, s, v, m, now);
                return;
            }
            if (m.BattleWindow == 0 || m.BattleDepth != 0 || v.ActingActor != BattleView.NoActor || now - _phaseAt < 1.5) return;
            // every update: no actor the game won't aim at is listed, labelled, plated or given a gauge; every real target is listed
            int hidden = 0, kept = 0, mined = 0;
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                if (!b.Monster) continue;
                bool listed = false, labelled = mr.DrawnTitle("encounters", "hp" + b.Index) != null, plated = false;
                foreach (var mb in mr.State.Battlers) if (mb.Index == b.Index) { listed = true; break; }
                string plateId = "fiend_p_" + b.Index;
                foreach (var p in mr.Host.HudPlates) if (p.ModId == "boss-bars" && p.Visible && p.Id == plateId) { plated = true; break; }
                if (b.NotTarget && b.InOrder) mined++;
                line.Append($" #{b.Index}(m{b.Id & 0xfff:d3},f=0x{b.Flags:x2}):{(b.NotTarget ? "not-target" : "target")}{(listed ? ",listed" : "")}{(labelled ? ",label" : "")}{(plated ? ",plate" : "")}{(b.InOrder ? ",ctb" : "")}");
                if (b.NotTarget)
                {
                    hidden++;
                    if (listed || labelled || plated || EnemyLimitRules.ShouldShow(b, v.BattleActive, s.Effects.Magic))
                    { Finish(false, $"not-target #{b.Index} shown:{line}"); return; }
                }
                else if (!b.Dead)
                {
                    kept++;
                    if (!listed) { Finish(false, $"target #{b.Index} missing from ffxu.state.battlers:{line}"); return; }
                }
            }
            bool bossBar = mr.HudView != null && mr.HudView.TryGetGroupShown("boss-bars", "boss", out _, out _);
            switch (_phase)
            {
                case 0:
                    Debug.Log($"ffx battle-info: not-target hidden={hidden} kept={kept} windows={mr.WindowsShown} plates={mr.HudPlatesShown} bossBar={bossBar}:{line}");
                    if (hidden == 0 && GameSettings.Flag("not-target-expect")) { Finish(false, "no not-target slot in this battle:" + line); return; }
                    Shot("not-target-remastered", 6);
                    Go(1, now);
                    break;
                case 1:
                    LiveLook.Set(true, "selftest");
                    Shot("not-target-classic", 8);
                    Go(2, now);
                    break;
                case 2:
                    LiveLook.Set(false, "selftest");
                    if (++_ntChecks < 3) { Go(2, now); _phaseAt = now - 1.0; return; }
                    _ntHidden = hidden;
                    _ntKept = kept;
                    if (GameSettings.Flag("urn-hit-attack")) { Go(10, now); break; }
                    if (GameSettings.Flag("not-target-mines"))
                    {
                        Go(3, now);
                        break;
                    }
                    if (GameSettings.Flag("not-target-trigger"))
                    {
                        Go(6, now);
                        break;
                    }
                    Finish(true, $"not-target PASS (hidden={hidden} kept={kept} plates={mr.HudPlatesShown} bossBar={bossBar}{line})");
                    break;
                case 3:
                    // Wait for Spectral Keeper to lay Glyph Mines (mined circles enter CTB order with InOrder=true while staying NotTarget)
                    if (mined > 0)
                    {
                        if (_spedUp) { _spedUp = false; host.Game!.SetSpeed(1.0); }
                        var eff = new System.Text.StringBuilder();
                        foreach (var e in s.Effects.Running)
                            eff.Append($" [{e.Slot}:id=0x{e.Id:x8},chr={e.Character},k={e.Kind},end={e.Ended}]");
                        Debug.Log($"ffx battle-info: mines active mined={mined} running={s.Effects.Running.Count} magic={s.Effects.Magic} plates={mr.HudPlatesShown} bossBar={bossBar}:{eff} |{line}");
                        Shot("mines-remastered", 6);
                        Go(4, now);
                        break;
                    }
                    // Keep party alive with Supercharge (F2 = 0x3c) and 2x speed while Defending to Spectral Keeper's Glyph Mine turn
                    if (!s.Boosters.Powerup) { Tap(host, s, 0x3c, now, 0.5); break; }
                    if (!_spedUp) { _spedUp = true; host.Game!.SetSpeed(2.0); }
                    Tap(host, s, Defend, now, 0.4);
                    break;
                case 4:
                    LiveLook.Set(true, "selftest");
                    Shot("mines-classic", 8);
                    Go(5, now);
                    break;
                case 5:
                    LiveLook.Set(false, "selftest");
                    if (GameSettings.Flag("not-target-trigger"))
                    {
                        Go(6, now);
                        break;
                    }
                    Finish(true, $"not-target+mines PASS (hidden={hidden} kept={kept} mined={mined} plates={mr.HudPlatesShown} bossBar={bossBar}{line})");
                    break;
            }
        }

        // ---- B516 magic-urn-helper: urn-hit (attack the badged urn once, badge must clear/move) --

        private void TickUrnHit(GameHost host, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var v = data.View;
            var m = s.Menus;
            var mr = ModRuntime.Instance;
            if (!EnterBattle(host, s, now)) return;
            if (mr == null || !mr.On || !data.Available || !v.InBattle) return;
            if (!mr.State.MagicUrnKnown) return; // pick may not be rolled yet; m202's first turn sets it
            var st = mr.State;
            // The urns take turns between picks and their magic wipes an unboosted party (live run:
            // "battle_end lost ... party down" after one hit). Supercharge (F2 = 0x3c, the mines-mode
            // pattern) keeps them alive through the picks, as for Spectral Keeper. Its own timer,
            // not the shared tap gate: the attack drive taps every frame gap and starved F2 until
            // pick 4 died anyway (live run 4: three hits landed, then party down).
            if (_phase >= 10 && !s.Boosters.Powerup && now >= _nextPowerup)
            {
                _nextPowerup = now + 0.5;
                host.TapUpdates(0x3c, 2);
            }
            // Cursor proof (B522 item 3): log which urn the game's targeted flag is on, its head x/y, and which
            // slots carry RIGHT / TARGET badges — once per change, so the log proves the marker tracks the cursor.
            {
                int targeted = -1; float tx = 0f, ty = 0f;
                foreach (var b in st.Battlers)
                    if (b.Targeted && b.Index >= 20 && b.Index <= 24) { targeted = b.Index; tx = b.X; ty = b.Y; }
                int rightSlot = -1, targetSlot = -1;
                for (int slot = 20; slot <= 24; slot++)
                {
                    if (mr.Host.Badges.Find("magic-urn-helper", slot, "urn") != null) rightSlot = slot;
                    if (mr.Host.Badges.Find("magic-urn-helper", slot, "urn-target") != null) targetSlot = slot;
                }
                int key = targeted * 100 + (rightSlot + 1) * 10 + (targetSlot + 1);
                if (key != _urnLoggedTargeted)
                {
                    _urnLoggedTargeted = key;
                    Debug.Log($"ffx battle-info: urn-hit cursor targeted={targeted} x={tx:F3} y={ty:F3} rightBadge={rightSlot} targetBadge={targetSlot} pick={st.MagicUrnPick} mask={st.MagicUrnHitMask}");
                }
            }
            if (!_urnLoggedMask && (st.MagicUrnHitMask != 0 || _phase >= 10))
            {
                _urnLoggedMask = true;
                Debug.Log($"ffx battle-info: urn-hit phase={_phase} pick={st.MagicUrnPick} mask={st.MagicUrnHitMask} badge20={mr.Host.Badges.Find("magic-urn-helper", 20, "urn") != null} badge21={mr.Host.Badges.Find("magic-urn-helper", 21, "urn") != null} badge22={mr.Host.Badges.Find("magic-urn-helper", 22, "urn") != null} badge23={mr.Host.Badges.Find("magic-urn-helper", 23, "urn") != null} badge24={mr.Host.Badges.Find("magic-urn-helper", 24, "urn") != null}");
            }
            if (_phase < 10) return; // phases 0-2 already ran in TickNotTarget (shots taken there)
            if (now - _phaseAt > 90.0)
            {
                Finish(false, $"urn-hit stalled phase={_phase} target={_urnTarget} mask={st.MagicUrnHitMask} pick={st.MagicUrnPick} known={st.MagicUrnKnown}");
                return;
            }
            switch (_phase)
            {
                case 10:
                    // Find the badged urn; shot before the hit, then attack it once.
                    if (_urnTarget < 0)
                    {
                        for (int slot = 20; slot <= 24; slot++)
                            if (mr.Host.Badges.Find("magic-urn-helper", slot, "urn") != null) { _urnTarget = slot; break; }
                        if (_urnTarget < 0)
                        {
                            if (now - _phaseAt > 15.0)
                                Finish(false, $"urn-hit: no badge after 15s (pick={st.MagicUrnPick} mask={st.MagicUrnHitMask})");
                            return;
                        }
                        Debug.Log($"ffx battle-info: urn-hit pick#{_urnHits + 1} target slot={_urnTarget} pick={st.MagicUrnPick} mask={st.MagicUrnHitMask}");
                        Shot(_urnHits == 0 ? "urn-hit-before" : $"urn-hit-pick{_urnHits + 1}", 6);
                        Go(11, now);
                        return;
                    }
                    break;
                case 11:
                    // Drive one Attack on the badged urn: depth 0 Confirm (cursor 0 = Attack) opens the target
                    // pick, then PickTarget moves the cursor onto our urn and Confirm fires, exactly as
                    // RonsoHintSelfTest.DriveLancet does. Messages (Bingo!/Wrong!) are confirmed through.
                    if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.35); return; }
                    if (v.ActingActor != BattleView.NoActor) return;
                    if (m.BattleTarget.Open)
                    {
                        if (m.BattleTarget.Character == _urnTarget) Tap(host, s, Confirm, now, 0.4);
                        else if (data.PickTarget != null) { data.PickTarget(_urnTarget, true); Tap(host, s, Confirm, now, 0.4); }
                        else Tap(host, s, Down, now, 0.3);
                        if (m.BattleTarget.Character == _urnTarget) { _urnAttacked = true; Go(12, now); }
                        return;
                    }
                    if (m.BattleDepth >= 1)
                    {
                        // A submenu (e.g. caught here before) got opened: back out to the command list.
                        Tap(host, s, Cancel, now, 0.35);
                        return;
                    }
                    if (m.BattleWindow != 0) Tap(host, s, Confirm, now, 0.35);
                    break;
                case 12:
                    // Attack in flight / resolving, or (if the confirm raced the cursor) still in the menu:
                    // keep driving until the hit mask gains our target's bit. Messages confirm through.
                    if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.35); break; }
                    if (v.ActingActor == BattleView.NoActor && m.BattleTarget.Open)
                    {
                        if (m.BattleTarget.Character == _urnTarget) Tap(host, s, Confirm, now, 0.4);
                        else if (data.PickTarget != null) { data.PickTarget(_urnTarget, true); Tap(host, s, Confirm, now, 0.4); }
                        else Tap(host, s, Down, now, 0.3);
                    }
                    else if (v.ActingActor == BattleView.NoActor && m.BattleWindow != 0 && m.BattleDepth == 0)
                    {
                        Tap(host, s, Confirm, now, 0.35);
                    }
                    if ((st.MagicUrnHitMask & (1u << (_urnTarget - 20))) != 0)
                    {
                        _urnSeenMask = st.MagicUrnHitMask;
                        _urnHits++;
                        _urnHitSlots.Add(_urnTarget);
                        Debug.Log($"ffx battle-info: urn-hit landed #{_urnHits} target={_urnTarget} mask={st.MagicUrnHitMask} pick={st.MagicUrnPick}");
                        Shot(_urnHits == 1 ? "urn-hit-after" : $"urn-hit-after{_urnHits}", 10);
                        Go(13, now);
                    }
                    break;
                case 13:
                    // Badge must have cleared from (or moved off) the hit slot; nothing on the trap either.
                    {
                        bool onTarget = mr.Host.Badges.Find("magic-urn-helper", _urnTarget, "urn") != null;
                        int trap = 20 + st.MagicUrnPick;
                        bool onTrap = st.MagicUrnPick >= 0 && st.MagicUrnPick <= 4 && mr.Host.Badges.Find("magic-urn-helper", trap, "urn") != null;
                        Debug.Log($"ffx battle-info: urn-hit after target={_urnTarget} pick={st.MagicUrnPick} mask={st.MagicUrnHitMask} onTarget={onTarget} onTrap={onTrap}");
                        if (onTarget) { Finish(false, $"urn-hit: badge still on hit slot {_urnTarget} (mask=0x{st.MagicUrnHitMask:x})"); return; }
                        if (onTrap) { Finish(false, $"urn-hit: badge on trap slot {trap}"); return; }
                        // B522: keep attacking the newly badged urn through 4+ picks (or until the badge is gone).
                        int nextBadge = -1;
                        for (int slot = 20; slot <= 24; slot++)
                            if (mr.Host.Badges.Find("magic-urn-helper", slot, "urn") != null) { nextBadge = slot; break; }
                        if (_urnHits < 4 && nextBadge >= 0)
                        {
                            _urnTarget = -1; // phase 10 re-finds the (moved) badged urn and shots it
                            _urnAttacked = false;
                            Go(10, now);
                            return;
                        }
                        if (_urnHits < 2)
                        {
                            Finish(false, $"urn-hit: only {_urnHits} hit(s) landed before the badge cleared (mask=0x{st.MagicUrnHitMask:x})");
                            return;
                        }
                        Finish(true, $"urn-hit PASS (hits={_urnHits} slots={string.Join(",", _urnHitSlots)} pick={st.MagicUrnPick} mask=0x{st.MagicUrnHitMask:x} nextBadge={nextBadge})");
                    }
                    break;
            }
        }

        private void TickNotTargetTrigger(GameHost host, Snapshot s, BattleView v, Menus m, double now)
        {
            if (now - _phaseAt > 25.0)
            {
                Finish(false, $"not-target-trigger stalled in phase={_phase} window={m.BattleWindow} depth={m.BattleDepth} targetOpen={m.BattleTarget.Open} acting={v.ActingActor} cmd=0x{v.ActingCommand:x4}");
                return;
            }
            // Observe Trigger Command execution as soon as the actor begins it
            if (_phase >= 7 && v.ActingActor != BattleView.NoActor && v.ActingCommand != 0xffff
                && (v.ActingCommand == _ntTriggerCmd || (v.ActingCommand >= 0x3100 && v.ActingCommand < 0x3200)))
            {
                Debug.Log($"ffx battle-info: trigger used actor={v.ActingActor} cmd=0x{v.ActingCommand:x4} targets=0x{v.ActingTargets:x8}");
                Finish(true, $"not-target+trigger PASS (hidden={_ntHidden} kept={_ntKept} actor={v.ActingActor} trigger=0x{v.ActingCommand:x4} targets=0x{v.ActingTargets:x8})");
                return;
            }
            switch (_phase)
            {
                case 6:
                    // Wait for a party turn with TriggerReady (Defend other turns, e.g. Yuna before Tidus in Oblitzerator/Evrae Altana)
                    if (m.BattleWindow == 0 || v.ActingActor != BattleView.NoActor) return;
                    if (m.BattleDepth >= 1 && v.List.Open)
                    {
                        Go(7, now);
                        break;
                    }
                    var active = v.Find(m.BattleCharacter);
                    if (active == null) return;
                    if (active.TriggerReady)
                    {
                        _ntTriggerActor = active.Index;
                        _ntTriggerCmd = -1;
                        _ntLoggedDepth = -1;
                        _ntLoggedTargetPick = false;
                        Tap(host, s, Left, now, 0.45);
                    }
                    else
                    {
                        Tap(host, s, Defend, now, 0.45);
                    }
                    break;
                case 7:
                    // Left page / Trigger Command list open: choose the usable non-Overdrive Trigger Command cell
                    if (m.BattleTarget.Open)
                    {
                        Go(8, now);
                        break;
                    }
                    if (!v.List.Open || v.List.Count <= 0) return;
                    int want = -1;
                    for (int i = 0; i < v.List.Count; i++)
                    {
                        var c = v.List.Cells[i];
                        if (c.Id == ListCell.Empty || c.Usable < 0 || c.Overdrive) continue;
                        if (c.Id >= 0x3100 && c.Id < 0x3200) { want = i; break; }
                        if (want < 0) want = i;
                    }
                    if (want < 0)
                    {
                        Finish(false, $"not-target-trigger: no usable Trigger Command cell in depth={m.BattleDepth} win=0x{v.List.Window:x} count={v.List.Count}");
                        return;
                    }
                    var chosen = v.List.Cells[want];
                    if (chosen.Id >= 0x3100 && chosen.Id < 0x3200) _ntTriggerCmd = chosen.Id;
                    if (_ntLoggedDepth != m.BattleDepth)
                    {
                        _ntLoggedDepth = m.BattleDepth;
                        Debug.Log($"ffx battle-info: trigger menu actor={_ntTriggerActor} depth={m.BattleDepth} win=0x{v.List.Window:x} count={v.List.Count} cursor={v.List.Cursor} want={want} id=0x{chosen.Id:x4}");
                    }
                    if (v.List.Cursor < want) Tap(host, s, Down, now, 0.35);
                    else if (v.List.Cursor > want) Tap(host, s, Up, now, 0.35);
                    else Tap(host, s, Confirm, now, 0.45);
                    break;
                case 8:
                    // Target selection open: confirm at least one NotTarget event prop is targetable, then confirm the command
                    if (!m.BattleTarget.Open)
                    {
                        Go(9, now);
                        break;
                    }
                    if (!_ntLoggedTargetPick)
                    {
                        TargetList.Build(v, m.BattleTarget, s.Battlers, _ntTargets, _ntOtherTargets);
                        int ntCount = 0;
                        var tsb = new System.Text.StringBuilder();
                        for (int i = 0; i < _ntTargets.Count; i++)
                        {
                            int idx = _ntTargets[i];
                            var bi = v.Find(idx);
                            if (bi != null && bi.NotTarget) ntCount++;
                            if (i > 0) tsb.Append(',');
                            tsb.Append('#').Append(idx);
                            if (bi != null && bi.NotTarget) tsb.Append("(not-target)");
                        }
                        Debug.Log($"ffx battle-info: trigger target-pick actor={_ntTriggerActor} cmd=0x{_ntTriggerCmd:x4} side={m.BattleTarget.Side} targets=[{tsb}] notTarget={ntCount}");
                        _ntLoggedTargetPick = true;
                        if (ntCount == 0)
                        {
                            Finish(false, $"not-target-trigger: no NotTarget event prop in target list [{tsb}] for cmd=0x{_ntTriggerCmd:x4}");
                            return;
                        }
                    }
                    Tap(host, s, Confirm, now, 0.45);
                    break;
                case 9:
                    // Waiting for ActingCommand to reflect the confirmed Trigger Command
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
                    _gpuRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 1);
                    _costActive = true;
                    _costStart = now;
                    _mainMs.Clear();
                    _gpuMs.Clear();
                    _gcTotal = 0;
                    _modBytes = 0;
                    _modFrames = 0;
                    _allocStart = AllocCounter.TotalBytes();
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
            // review B272: the GPU's frame and the mods' own bytes (ModRuntime measures them around its Tick)
            if (_gpuRec.Valid && _gpuRec.Count > 0 && _gpuRec.LastValue > 0) _gpuMs.Add(_gpuRec.LastValue * 1e-6);
            if (ModRuntime.Instance is { LastFrameBytes: >= 0 } mods) { _modBytes += mods.LastFrameBytes; _modFrames++; }

            double want = _costDuration > 0 ? _costDuration : 10.0;
            if (now - _costStart >= want && _mainMs.Count >= 30)
            {
                Dist(_mainMs, out double meanMs, out double p95Ms, out double p99Ms);
                Dist(_gpuMs, out double gpuMean, out double gpuP95, out double gpuP99);
                long allocDelta = AllocCounter.Since(_allocStart);
                double meanGc = allocDelta >= 0 ? (double)allocDelta / _mainMs.Count : (double)_gcTotal / _mainMs.Count;
                double modGc = _modFrames > 0 ? (double)_modBytes / _modFrames : -1;
                DisposeRecorders();
                Finish(true, string.Format(CultureInfo.InvariantCulture,
                    "cost frames={0} mean_main_ms={1:F3} p95_main_ms={2:F3} p99_main_ms={3:F3} gpu_frames={4} " +
                    "mean_gpu_ms={5:F3} p95_gpu_ms={6:F3} p99_gpu_ms={7:F3} mean_gc_b={8:F1} mods_gc_b={9:F1}",
                    _mainMs.Count, meanMs, p95Ms, p99Ms, _gpuMs.Count, gpuMean, gpuP95, gpuP99, meanGc, modGc));
            }
        }

        private static void Dist(List<double> xs, out double mean, out double p95, out double p99)
        {
            mean = p95 = p99 = -1;
            if (xs.Count == 0) return;
            double sum = 0;
            for (int i = 0; i < xs.Count; i++) sum += xs[i];
            mean = sum / xs.Count;
            xs.Sort();
            p95 = xs[(int)Math.Min(xs.Count - 1, xs.Count * 0.95)];
            p99 = xs[(int)Math.Min(xs.Count - 1, xs.Count * 0.99)];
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
