// SPDX-License-Identifier: MIT OR Apache-2.0
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B193 (<c>petrify-look</c>): live player verification for petrified party members,
    /// petrified monsters, Soft/Esuna cure clearing, and petrify shatter crumble in both Classic
    /// and Remastered looks.
    /// <list type="bullet">
    /// <item><c>--selftest-petrify=party --devsave=45 --battle=30,0,4 [--petrify-cure] [--petrify-shatter] [--petrify-shots=DIR]</c></item>
    /// <item><c>--selftest-petrify=monster --devsave=N --battle=3,0,0 [--petrify-shots=DIR]</c></item>
    /// <item><c>--selftest-petrify=probe --devsave=N --battle=30,0,4</c> (prints party items/commands and exits)</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(216)]
    internal sealed class PetrifySelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Triangle = 0x2f;
        private const int Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd;

        private enum Step
        {
            Field,
            WaitPetrify,
            CaptureLooks,
            Cure,
            WaitCureClear,
            WaitShatter,
            CaptureShatter,
            Probe,
            Done,
        }

        private string _mode = "party";
        private string _battle = "30,0,4";
        private string _party = "";
        private string? _shotDir;
        private bool _wantCure, _wantShatter, _expectDisabled;
        private float _speed = 1f;

        private Step _step;
        private double _started, _stepSince, _nextTap;
        private uint _tapAt;
        private bool _done, _busy;

        private ushort _stoneSlot;
        private int _stoneBattler = -1;
        private bool _sawMidRamp;
        private float _peakWeight;
        private bool _sawCureMidRamp;
        private int _shatterFrames, _shatterChunksPeak, _shatterShots;
        private bool _shatterHadRagdoll;
        private int _probeStep;
        private string _menuSeen = "";
        private int _captureStage;
        private int _captureWait;
        private readonly HashSet<int> _noPetrifyChars = new();
        private int _monsterStoneShots;
        private double _petrifyFirstSeen = -1;
        private bool _cureSubmitted;
        private bool _sawShatterEvent;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-petrify") != null || GameSettings.Flag("selftest-petrify"))
                new GameObject("Petrify check").AddComponent<PetrifySelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-petrify") ?? "party").Trim().ToLowerInvariant();
            if (_mode.Length == 0 || _mode == "true") _mode = "party";
            _battle = GameSettings.Arg("battle") ?? (_mode == "monster" ? "3,0,0" : "30,0,4");
            _party = GameSettings.Arg("party") ?? "";
            _wantCure = GameSettings.Flag("petrify-cure");
            _wantShatter = GameSettings.Flag("petrify-shatter");
            _expectDisabled = ActorStoneLook.Disabled;
            if (float.TryParse(GameSettings.Arg("petrify-speed") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out float spd) && spd > 0f)
                _speed = spd;
            var dir = GameSettings.Arg("petrify-shots");
            _shotDir = dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            if (_shotDir != null) Directory.CreateDirectory(_shotDir);
            _started = _stepSince = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_done || _busy || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }

            double now = Time.realtimeSinceStartupAsDouble;
            int timeout = GameSettings.Int("selftest-timeout", 210);
            if (now - _started > timeout)
            {
                Finish(false, $"timed out at step {_step} (stoneSlot={_stoneSlot}, peakWeight={_peakWeight:F2}, shatterBursts={StoneBursts()})");
                return;
            }

            var s = host.View.Current;
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world) return;

            switch (_step)
            {
                case Step.Field:
                    TickField(game, s, world, now);
                    break;
                case Step.Probe:
                    TickProbe(host, s, now);
                    break;
                case Step.WaitPetrify:
                    TickWaitPetrify(host, game, s, world, now);
                    break;
                case Step.CaptureLooks:
                    TickCaptureLooks(s, world);
                    break;
                case Step.Cure:
                    TickCure(host, s, world, now);
                    break;
                case Step.WaitCureClear:
                    TickWaitCureClear(s, world, now);
                    break;
                case Step.WaitShatter:
                    TickWaitShatter(host, s, world, now);
                    break;
                case Step.CaptureShatter:
                    TickCaptureShatter(s, world, now);
                    break;
            }
        }

        private void TickField(Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            if (!s.World.Battle)
            {
                if (!s.World.PlayerControl || world.ModelsPending != 0 || world.Posed.Models == 0) return;
                HideOverlays();
                if (now >= _nextTap)
                {
                    _nextTap = now + 1.0;
                    if (_party.Length == 16)
                    {
                        var party = new byte[8];
                        for (int i = 0; i < 8; i++)
                            party[i] = byte.Parse(_party.AsSpan(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        game.SetBattleParty(party);
                    }
                    var parts = _battle.Split(',');
                    if (parts.Length == 3)
                    {
                        game.RequestBattle(
                            int.Parse(parts[0], CultureInfo.InvariantCulture),
                            int.Parse(parts[1], CultureInfo.InvariantCulture),
                            int.Parse(parts[2], CultureInfo.InvariantCulture));
                    }
                    Debug.Log($"ffx selftest petrify: requested battle {_battle} mode={_mode}");
                }
                return;
            }

            HideOverlays();
            if (_speed > 1.01f)
                game.SetSpeed(_speed);
            _step = _mode == "probe" ? Step.Probe : Step.WaitPetrify;
            _stepSince = now;
            Debug.Log($"ffx selftest petrify: entered battle {s.World.Level} at update {s.Update}");
        }

        private void TickProbe(GameHost host, Snapshot s, double now)
        {
            var m = s.Menus;
            var view = BattleData.Shared.View;
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor)
            {
                if (now - _stepSince > 1.5 && now >= _nextTap)
                {
                    host.TapUpdates(Confirm, 1);
                    _nextTap = now + 0.5;
                }
                return;
            }
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;

            var text = BattleData.Shared.Text;
            if (text == null) return;

            if (_probeStep == 0)
            {
                LogCurrentMenu(m, text, "main");
                int itemRow = Row(m, "Item");
                if (itemRow >= 0)
                {
                    DriveToRowAndConfirm(host, s, m, itemRow, now);
                    if (m.BattleDepth > 0) _probeStep = 1;
                    return;
                }
                _probeStep = 2;
            }
            else if (_probeStep == 1)
            {
                if (m.BattleDepth > 0)
                {
                    LogList(view.List, text, "Item");
                    host.TapUpdates(Cancel, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.4;
                    _probeStep = 2;
                    return;
                }
                _probeStep = 2;
            }
            else
            {
                // Log battlers and save items too
                var items = new List<string>();
                for (int i = 0; i < s.Save.Items.Count; i++)
                {
                    var it = s.Save.Items[i];
                    if (it.Count > 0) items.Add($"{it.Id:X4}:{text.Kernel(it.Id)}x{it.Count}");
                }
                Debug.Log($"ffx selftest petrify: save items ({items.Count}): {string.Join(", ", items)}");
                var battlers = new List<string>();
                for (int i = 0; i < view.BattlerCount; i++)
                {
                    var b = view.Battlers[i];
                    battlers.Add($"#{b.Index}(slot={b.Slot},id={b.Id:X4},stone={b.Stone})");
                }
                Debug.Log($"ffx selftest petrify: battlers: {string.Join(", ", battlers)}");
                Finish(true, $"probe complete ({items.Count} items)");
            }
        }

        private void TickWaitPetrify(GameHost host, Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            // Check if a shatter happened immediately (e.g. Petrify Grenade on a vulnerable monster).
            if (_mode == "monster")
            {
                bool evShatter = false;
                var events = s.Effects.Events;
                for (int i = 0; i < events.Count; i++)
                {
                    if (StoneCrumble.IsShatterEvent(events[i])) { evShatter = true; break; }
                }
                if (StoneBursts() > 0 || evShatter)
                {
                    _sawShatterEvent = true;
                    Debug.Log($"ffx selftest petrify: monster shatter detected! bursts={StoneBursts()} chunks={StoneChunks()} classic={Looks.LiveLook.Classic} disabled={_expectDisabled}");
                    _step = Step.CaptureShatter;
                    _stepSince = now;
                    return;
                }
            }

            // Look for a petrified target (party member in party mode, monster in monster mode).
            var view = BattleData.Shared.View;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                bool wantSide = _mode == "monster" ? b.Monster : !b.Monster;
                if (!wantSide || b.Slot < 0) continue;
                ushort slot = (ushort)b.Slot;
                if (world.StoneLook.RawIsPetrified(slot) || b.Stone)
                {
                    float w = world.StoneLook.StoneWeightOf(slot);
                    if (w > 0.05f && w < 0.95f) _sawMidRamp = true;
                    if (w > _peakWeight) _peakWeight = w;
                    _stoneSlot = slot;
                    _stoneBattler = b.Index;

                    // Petrified monsters shatter quickly (typically <1.5s), so capture immediately as soon as stone shows.
                    if (_mode == "monster")
                    {
                        if (_monsterStoneShots < 10 && (_monsterStoneShots == 0 || w >= 0.35f || Looks.LiveLook.Classic || _expectDisabled))
                        {
                            int idx = _monsterStoneShots++;
                            string lookTag = _expectDisabled ? "before" : (Looks.LiveLook.Classic ? "classic" : "remastered");
                            Debug.Log($"ffx selftest petrify: monster #{b.Index} slot {slot} stone frame {idx} at upd={s.Update} weight={w:F3}");
                            StartCoroutine(CaptureAndAdvance($"petrify-monster-{lookTag}-{idx:D2}.png", () => { }));
                        }
                        return;
                    }

                    if (_petrifyFirstSeen < 0) _petrifyFirstSeen = now;
                    bool fxClear = view.ActingActor == BattleView.NoActor && s.Effects.Magic < 0;
                    bool weightDone = _expectDisabled || Looks.LiveLook.Classic || w >= 0.98f;
                    bool ready = (weightDone && fxClear) || (now - _petrifyFirstSeen > 6.0);
                    if (ready)
                    {
                        Debug.Log($"ffx selftest petrify: target battler #{b.Index} slot {slot} petrified at upd={s.Update} weight={w:F3} midRamp={_sawMidRamp} magic={s.Effects.Magic}");
                        _step = Step.CaptureLooks;
                        _captureStage = 0;
                        _captureWait = 2;
                        _stepSince = now;
                        return;
                    }
                    return;
                }
            }

            // In Classic or --no-petrify-look monster mode, StoneCrumble does not run: finish once monster stone shots are captured and monster shatters/clears.
            if (_mode == "monster" && _monsterStoneShots > 0 && (Looks.LiveLook.Classic || _expectDisabled)
                && !world.StoneLook.RawIsPetrified(_stoneSlot))
            {
                Finish(true, $"monster stone captured in {(Looks.LiveLook.Classic ? "classic" : "before")} ({_monsterStoneShots} shots, bursts={StoneBursts()})");
                return;
            }

            // Otherwise drive turns so petrification happens.
            var m = s.Menus;
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor)
            {
                if (now - _stepSince > 1.5 && now >= _nextTap && s.Messages.Count > 0)
                {
                    host.TapUpdates(Confirm, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.5;
                }
                return;
            }
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;

            if (_mode == "monster")
            {
                DriveMonsterPetrify(host, s, m, view, now);
            }
            else
            {
                // Party mode: Triangle defends immediately so Basilisk gets turns fast without dying.
                host.TapUpdates(Triangle, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.35;
            }
        }

        private void DriveMonsterPetrify(GameHost host, Snapshot s, Menus m, BattleView view, double now)
        {
            var text = BattleData.Shared.Text;
            if (text == null) return;

            if (m.BattleTarget.Open)
            {
                if (m.BattleTarget.Character >= 0x14)
                {
                    host.TapUpdates(Confirm, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.5;
                    return;
                }
                for (int i = 0; i < view.BattlerCount; i++)
                {
                    var b = view.Battlers[i];
                    if (b.Monster && !b.Dead && !b.Stone)
                    {
                        BattleData.Shared.PickTarget?.Invoke(b.Index, true);
                        _tapAt = s.Update;
                        _nextTap = now + 0.5;
                        return;
                    }
                }
                host.TapUpdates(Confirm, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.5;
                return;
            }

            if (m.BattleDepth > 0)
            {
                int idx = FindListCell(view.List, text, "Petrify Grenade", "Break", "Use");
                if (idx >= 0)
                {
                    int key = CommandList.Step(view.List.Cursor, idx, view.List.Columns, view.List.Count);
                    if (key == 0)
                        Debug.Log($"ffx selftest petrify: choosing '{text.Kernel(view.List.Cells[idx].Id)}' at depth={m.BattleDepth} idx={idx}");
                    host.TapUpdates(key == 0 ? Confirm : key, 1);
                    _tapAt = s.Update;
                    _nextTap = now + (key == 0 ? 0.35 : 0.12);
                    return;
                }
                LogList(view.List, text, $"depth{m.BattleDepth}-char{m.BattleCharacter}");
                _noPetrifyChars.Add(m.BattleCharacter);
                host.TapUpdates(Cancel, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.4;
                return;
            }

            // Depth 0: prefer Use, Special (contains Rikku's Use), or Black Magic (Break); pass turn for others.
            if (!_noPetrifyChars.Contains(m.BattleCharacter))
            {
                int row = Row(m, "Use");
                if (row < 0) row = Row(m, "Special");
                if (row < 0) row = Row(m, "Black Magic");
                if (row >= 0)
                {
                    DriveToRowAndConfirm(host, s, m, row, now);
                    return;
                }
                _noPetrifyChars.Add(m.BattleCharacter);
            }
            host.TapUpdates(Triangle, 1);
            _tapAt = s.Update;
            _nextTap = now + 0.35;
        }

        private void TickCaptureLooks(Snapshot s, StateView3D world)
        {
            if (_captureWait > 0) { _captureWait--; return; }

            string tag = _mode == "monster" ? "monster" : "party";
            if (_expectDisabled)
            {
                if (_captureStage == 0)
                {
                    StartCoroutine(CaptureAndAdvance($"petrify-{tag}-before.png", () =>
                    {
                        SetCloseUp(s, world, _stoneSlot);
                        _captureStage = 1;
                        _captureWait = 3;
                    }));
                }
                else
                {
                    StartCoroutine(CaptureAndAdvance($"petrify-{tag}-before-closeup.png", () =>
                    {
                        world.CloseUp = null;
                        Finish(true, $"before shots captured for {tag} slot {_stoneSlot}");
                    }));
                }
                return;
            }

            switch (_captureStage)
            {
                case 0:
                    LiveLook.Set(false, "petrify-selftest");
                    world.CloseUp = null;
                    _captureStage = 1;
                    _captureWait = 3;
                    break;
                case 1:
                    StartCoroutine(CaptureAndAdvance($"petrify-{tag}-remastered.png", () =>
                    {
                        SetCloseUp(s, world, _stoneSlot);
                        _captureStage = 2;
                        _captureWait = 3;
                    }));
                    break;
                case 2:
                    StartCoroutine(CaptureAndAdvance($"petrify-{tag}-closeup-remastered.png", () =>
                    {
                        LiveLook.Set(true, "petrify-selftest");
                        world.CloseUp = null;
                        _captureStage = 3;
                        _captureWait = 4;
                    }));
                    break;
                case 3:
                    StartCoroutine(CaptureAndAdvance($"petrify-{tag}-classic.png", () =>
                    {
                        SetCloseUp(s, world, _stoneSlot);
                        _captureStage = 4;
                        _captureWait = 3;
                    }));
                    break;
                case 4:
                    StartCoroutine(CaptureAndAdvance($"petrify-{tag}-closeup-classic.png", () =>
                    {
                        LiveLook.Set(false, "petrify-selftest");
                        world.CloseUp = null;
                        if (_wantCure)
                        {
                            _step = Step.Cure;
                            _stepSince = Time.realtimeSinceStartupAsDouble;
                        }
                        else if (_wantShatter)
                        {
                            _step = Step.WaitShatter;
                            _stepSince = Time.realtimeSinceStartupAsDouble;
                        }
                        else
                        {
                            Finish(true, $"{tag} petrified verified (slot={_stoneSlot}, peakWeight={_peakWeight:F2}, midRamp={_sawMidRamp})");
                        }
                    }));
                    break;
            }
        }

        private void TickCure(GameHost host, Snapshot s, StateView3D world, double now)
        {
            if (!world.StoneLook.RawIsPetrified(_stoneSlot))
            {
                _step = Step.WaitCureClear;
                _stepSince = now;
                return;
            }
            var m = s.Menus;
            var view = BattleData.Shared.View;
            var text = BattleData.Shared.Text;
            if (_cureSubmitted && m.BattleWindow == 0 && !m.BattleTarget.Open)
            {
                _step = Step.WaitCureClear;
                _stepSince = now;
                return;
            }
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor || text == null) return;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;

            if (m.BattleTarget.Open)
            {
                if (_stoneBattler >= 0)
                {
                    Debug.Log($"ffx selftest petrify: targeting battler #{_stoneBattler} for cure (targetChar={m.BattleTarget.Character}, side={m.BattleTarget.Side})");
                    if (m.BattleTarget.Character == _stoneBattler)
                    {
                        host.TapUpdates(Confirm, 1);
                        _cureSubmitted = true;
                    }
                    else
                    {
                        BattleData.Shared.PickTarget?.Invoke(_stoneBattler, true);
                        _cureSubmitted = true;
                    }
                    _tapAt = s.Update;
                    _nextTap = now + 0.5;
                    return;
                }
                host.TapUpdates(Confirm, 1);
                _cureSubmitted = true;
                _tapAt = s.Update;
                _nextTap = now + 0.5;
                return;
            }

            if (m.BattleDepth > 0)
            {
                int idx = FindListCell(view.List, text, "Soft", "Remedy", "Al Bhed Potion", "Esuna");
                if (idx >= 0)
                {
                    int key = CommandList.Step(view.List.Cursor, idx, view.List.Columns, view.List.Count);
                    if (key == 0)
                        Debug.Log($"ffx selftest petrify: choosing cure '{text.Kernel(view.List.Cells[idx].Id)}' at idx={idx}");
                    host.TapUpdates(key == 0 ? Confirm : key, 1);
                    _tapAt = s.Update;
                    _nextTap = now + 0.35;
                    return;
                }
                host.TapUpdates(Cancel, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.4;
                return;
            }

            int row = Row(m, "Item");
            if (row < 0) row = Row(m, "White Magic");
            if (row >= 0) DriveToRowAndConfirm(host, s, m, row, now);
            else { host.TapUpdates(Triangle, 1); _tapAt = s.Update; _nextTap = now + 0.35; }
        }

        private void TickWaitCureClear(Snapshot s, StateView3D world, double now)
        {
            bool pet = world.StoneLook.RawIsPetrified(_stoneSlot);
            float w = world.StoneLook.StoneWeightOf(_stoneSlot);
            if (!pet && w > 0.05f && w < 0.95f) _sawCureMidRamp = true;
            if (!pet && w <= 0.001f)
            {
                StartCoroutine(CaptureAndAdvance("petrify-party-cured.png", () =>
                {
                    if (_wantShatter)
                    {
                        _step = Step.WaitShatter;
                        _stepSince = Time.realtimeSinceStartupAsDouble;
                    }
                    else
                    {
                        Finish(true, $"petrify + cure verified (slot={_stoneSlot}, peakWeight={_peakWeight:F2}, cureMidRamp={_sawCureMidRamp})");
                    }
                }));
            }
            else if (now - _stepSince > 24.0)
            {
                Finish(false, $"cure did not clear stone (pet={pet}, weight={w:F3})");
            }
        }

        private void TickWaitShatter(GameHost host, Snapshot s, StateView3D world, double now)
        {
            if (StoneBursts() > 0)
            {
                Debug.Log($"ffx selftest petrify: shatter burst detected at upd={s.Update}, bursts={StoneBursts()}, chunks={StoneChunks()}");
                _step = Step.CaptureShatter;
                _stepSince = now;
                return;
            }

            var m = s.Menus;
            var view = BattleData.Shared.View;
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor) return;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;

            if (m.BattleTarget.Open && _stoneBattler >= 0)
            {
                if (m.BattleTarget.Character == _stoneBattler)
                    host.TapUpdates(Confirm, 1);
                else
                    BattleData.Shared.PickTarget?.Invoke(_stoneBattler, true);
                _tapAt = s.Update;
                _nextTap = now + 0.5;
                return;
            }
            int atk = Row(m, "Attack");
            DriveToRowAndConfirm(host, s, m, atk >= 0 ? atk : 0, now);
        }

        private void TickCaptureShatter(Snapshot s, StateView3D world, double now)
        {
            _shatterFrames++;
            int chunks = StoneChunks();
            if (chunks > _shatterChunksPeak) _shatterChunksPeak = chunks;
            if (RagdollDirector.Instance is { Bodies: { Count: > 0 } }) _shatterHadRagdoll = true;

            if (_shotDir != null && _shatterShots < 16 && (_shatterFrames <= 10 || _shatterFrames % 3 == 0))
            {
                int idx = _shatterShots++;
                string prefix = _mode == "monster"
                    ? (_expectDisabled ? "monster-before-shatter" : (Looks.LiveLook.Classic ? "monster-classic-shatter" : "monster-remastered-shatter"))
                    : "shatter";
                StartCoroutine(CaptureAndAdvance($"{prefix}-{idx:D2}.png", () => { }));
                return;
            }

            if ((_shatterFrames > 15 && chunks == 0) || now - _stepSince > 3.5)
            {
                bool expectCrumble = !Looks.LiveLook.Classic && !_expectDisabled;
                bool ok = expectCrumble
                    ? (StoneBursts() > 0 && _shatterChunksPeak > 0 && !_shatterHadRagdoll)
                    : (_sawShatterEvent && StoneBursts() == 0 && !_shatterHadRagdoll);
                Finish(ok, $"shatter verified (bursts={StoneBursts()}, peakChunks={_shatterChunksPeak}, frames={_shatterFrames}, ragdoll={_shatterHadRagdoll}, classic={Looks.LiveLook.Classic}, disabled={_expectDisabled})");
            }
        }

        private void SetCloseUp(Snapshot s, StateView3D world, ushort slot)
        {
            var root = world.ActorRoot(slot);
            if (root == null) return;
            Vector3 center = root.position + Vector3.up * 9f;
            float dist = 24f;
            if (world.ActorModel(slot) is { } model)
            {
                var bounds = new Bounds(root.position + Vector3.up * 8f, Vector3.one * 8f);
                bool any = false;
                for (int i = 0; i < model.Parts.Count; i++)
                {
                    var r = model.Parts[i].Renderer;
                    if (r == null || !r.enabled) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (any)
                {
                    center = bounds.center;
                    dist = Mathf.Clamp(bounds.extents.magnitude * 2.1f, 16f, 52f);
                }
            }
            // Frame a 3/4 front close-up on the petrified fighter (character front is -root.forward in FFXU).
            Vector3 front = -root.forward;
            front.y = 0f;
            if (front.sqrMagnitude < 1e-3f) front = Vector3.forward;
            front.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, front).normalized;
            Vector3 dir = (front * 0.88f + side * 0.46f).normalized;
            world.CloseUp = (center + dir * dist + Vector3.up * (dist * 0.14f), center);
            world.CloseUpFov = 30f;
        }

        private IEnumerator CaptureAndAdvance(string filename, Action after)
        {
            _busy = true;
            yield return new WaitForEndOfFrame();
            if (_shotDir != null)
            {
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null)
                {
                    var path = Path.Combine(_shotDir, filename);
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    UnityEngine.Object.Destroy(tex);
                    Debug.Log($"ffx selftest petrify: saved {path}");
                }
            }
            _busy = false;
            after();
        }

        private void DriveToRowAndConfirm(GameHost host, Snapshot s, Menus m, int wanted, double now)
        {
            int press = m.BattleCursor == wanted ? Confirm : m.BattleCursor < wanted ? Down : Up;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.4;
            if (press == Confirm && !settled) return;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
        }

        private static int Row(Menus m, string name)
        {
            var text = BattleData.Shared.Text;
            if (text == null) return -1;
            int count = m.BattleIds.Length / 2;
            for (int i = 0; i < count; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == 0xffff) continue;
                var label = text.Kernel(id);
                if (string.Equals(label, name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static int FindListCell(CommandList list, UiText text, params string[] names)
        {
            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var c = list.Cells[i];
                    if (c.Id == ListCell.Empty || c.Usable < 0) continue;
                    var label = text.Kernel(c.Id);
                    if (string.Equals(label, names[n], StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }
            return -1;
        }

        private static void LogCurrentMenu(Menus m, UiText text, string tag)
        {
            var rows = new List<string>();
            int count = m.BattleIds.Length / 2;
            for (int i = 0; i < count; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == 0xffff) continue;
                rows.Add($"{i}:{id:X4}={text.Kernel(id)}");
            }
            Debug.Log($"ffx selftest petrify: menu[{tag}] char={m.BattleCharacter} rows=[{string.Join(", ", rows)}]");
        }

        private static void LogList(CommandList list, UiText text, string tag)
        {
            var cells = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                var c = list.Cells[i];
                if (c.Id == ListCell.Empty) continue;
                cells.Add($"{i}:{c.Id:X4}={text.Kernel(c.Id)}(u={c.Usable})");
            }
            Debug.Log($"ffx selftest petrify: list[{tag}] ({cells.Count}): {string.Join(", ", cells)}");
        }

        private static void HideOverlays()
        {
            foreach (var o in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private static int StoneBursts() => EffectsRuntime.Instance?.RemasterFx?.StoneCrumble.SpawnedBursts ?? 0;
        private static int StoneChunks() => EffectsRuntime.Instance?.RemasterFx?.StoneCrumble.ActiveChunks ?? 0;

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (StateView3D.Instance is { } world) world.CloseUp = null;
            LiveLook.Set(false, "petrify-selftest");
            Debug.Log($"ffx selftest petrify: {(ok ? "PASS" : "FAIL")} — {detail}");
            Application.Quit(ok ? 0 : 1);
        }
    }
}
