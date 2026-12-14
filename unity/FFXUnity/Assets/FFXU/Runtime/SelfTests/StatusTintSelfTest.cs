// SPDX-License-Identifier: MIT OR Apache-2.0
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B326 (<c>zombie-pulse</c>): live player verification for game actor shade-colour pulses
    /// (Zombie green, Berserk red, Curse dark, and neutral cure) in both Classic and Remastered looks,
    /// across ×1/×2/×4 speed, plus natural monster-inflicted Zombie verification.
    /// <list type="bullet">
    /// <item><c>--selftest-status-tint=all --devsave=7 --battle=6,0,0 [--status-tint-shots=DIR] [--status-tint-clip]</c></item>
    /// <item><c>--selftest-status-tint=natural --devsave=105 --battle=70,0,1 [--status-tint-shots=DIR]</c></item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(217)]
    internal sealed class StatusTintSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Triangle = 0x2f;

        private enum Step
        {
            Field,
            WaitReady,
            RunCase,
            CaptureShots,
            CaptureClip,
            VerifySpeeds,
            VerifyCure,
            WaitNaturalZombie,
            CaptureNatural,
            WaitSpellTint,
            VerifySpellReturn,
            Done,
        }

        private readonly struct StatusCase
        {
            public readonly string Name;
            public readonly ushort Status1;
            public readonly byte Stone;
            public readonly ushort Status2;
            public readonly bool IncludeMonster;
            public StatusCase(string name, ushort status1, byte stone, ushort status2, bool includeMonster)
            {
                Name = name; Status1 = status1; Stone = stone; Status2 = status2; IncludeMonster = includeMonster;
            }
        }

        private static readonly StatusCase[] Cases =
        {
            new StatusCase("zombie", 0x0002, 0, 0x0000, includeMonster: true),
            new StatusCase("berserk", 0x0200, 0, 0x0000, includeMonster: false),
            new StatusCase("curse", 0x0000, 0, 0x0400, includeMonster: false),
            new StatusCase("zombie-berserk", 0x0202, 0, 0x0000, includeMonster: false),
            new StatusCase("zombie-petrify", 0x0006, 1, 0x0000, includeMonster: false),
        };

        private string _mode = "all";
        private string _battle = "6,0,0";
        private string? _shotDir;
        private bool _wantClip;
        private bool _expectDisabled;
        private float _clipSpeed = 1f;
        private int _clipFrames = 75;
        private bool _cameraWasCloseUp;

        private Step _step;
        private double _started, _stepSince, _nextTap;
        private uint _tapAt;
        private bool _done, _busy;

        private int _caseIndex;
        private bool _caseApplied;
        private ushort _partySlot;
        private int _partyBattler = -1;
        private ushort _monsterSlot;
        private int _monsterBattler = -1;

        private Vector3 _minTint, _maxTint;
        private Vector3 _monsterMinTint;
        private bool _sawGreenSample, _sawRedSample;
        private int _tintSamples;

        private int _shotStage;
        private int _shotWait;
        private bool _naturalWaitingAction;

        private int _clipLook; // 0 = remastered, 1 = classic
        private readonly List<Texture2D> _clipBuffer = new();

        private int _speedIndex;
        private static readonly float[] SpeedsToVerify = { 1f, 2f, 4f, 8f };
        private double _speedSince;
        private int _speedFrames;
        private int _speedSmoothFrames;
        private float _speedMaxJump;
        private Vector4 _speedLastTint;
        private bool _speedHasLast;
        private readonly List<string> _speedSummaries = new();

        private readonly List<string> _caseSummaries = new();
        private ushort _spellSlot;
        private Vector3 _spellPeakTint = Vector3.one;
        private float _spellPeakDelta;
        private bool _spellShotTaken;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-status-tint") != null || GameSettings.Flag("selftest-status-tint"))
                new GameObject("Status tint check").AddComponent<StatusTintSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-status-tint") ?? "all").Trim().ToLowerInvariant();
            if (_mode.Length == 0 || _mode == "true") _mode = "all";
            _battle = GameSettings.Arg("battle") ?? (_mode == "natural" ? "70,0,1" : "6,0,0");
            _wantClip = GameSettings.Flag("status-tint-clip");
            _expectDisabled = ActorStoneLook.TintDisabled;
            if (float.TryParse(GameSettings.Arg("status-tint-speed") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out float spd) && spd > 0f)
                _clipSpeed = spd;
            _clipFrames = Mathf.Clamp(GameSettings.Int("status-tint-clip-frames", 75), 30, 150);
            var dir = GameSettings.Arg("status-tint-shots");
            _shotDir = dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            if (_shotDir != null) Directory.CreateDirectory(_shotDir);
            _started = _stepSince = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_done || _busy || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }

            double now = Time.realtimeSinceStartupAsDouble;
            int timeout = GameSettings.Int("selftest-timeout", 180);
            if (now - _started > timeout)
            {
                Finish(false, $"timed out at step {_step} (case={_caseIndex}, summaries={string.Join("; ", _caseSummaries)})");
                return;
            }

            var s = host.View.Current;
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world) return;

            switch (_step)
            {
                case Step.Field:
                    TickField(game, s, world, now);
                    break;
                case Step.WaitReady:
                    TickWaitReady(s, world, now);
                    break;
                case Step.RunCase:
                    TickRunCase(game, s, world, now);
                    break;
                case Step.CaptureShots:
                    TickCaptureShots(s, world, now);
                    break;
                case Step.CaptureClip:
                    TickCaptureClip(game, s, world);
                    break;
                case Step.VerifySpeeds:
                    TickVerifySpeeds(host, game, s, world, now);
                    break;
                case Step.VerifyCure:
                    TickVerifyCure(game, s, world, now);
                    break;
                case Step.WaitNaturalZombie:
                    TickWaitNaturalZombie(host, s, world, now);
                    break;
                case Step.CaptureNatural:
                    TickCaptureNatural(s, world, now);
                    break;
                case Step.WaitSpellTint:
                    TickWaitSpellTint(host, s, world, now);
                    break;
                case Step.VerifySpellReturn:
                    TickVerifySpellReturn(world, now);
                    break;
            }
        }

        private void TickField(Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            if (!s.World.Battle)
            {
                if (now - _stepSince > 60.0)
                {
                    Finish(false, $"stuck on field waiting for player control (level={s.World.Level} pending={world.ModelsPending} posed={world.Posed.Models})");
                    return;
                }
                if (!s.World.PlayerControl || world.Posed.Models == 0) return;
                HideOverlays();
                if (now >= _nextTap)
                {
                    _nextTap = now + 1.0;
                    var parts = _battle.Split(',');
                    if (parts.Length == 3
                        && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fId)
                        && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int gId)
                        && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fmId))
                    {
                        game.RequestBattle(fId, gId, fmId);
                    }
                    Debug.Log($"ffx selftest status-tint: requested battle {_battle} mode={_mode} disabled={_expectDisabled}");
                }
                return;
            }

            HideOverlays();
            _step = Step.WaitReady;
            _stepSince = now;
            Debug.Log($"ffx selftest status-tint: entered battle {s.World.Level} at update {s.Update}");
        }

        private void TickWaitReady(Snapshot s, StateView3D world, double now)
        {
            if (now - _stepSince > 45.0)
            {
                Finish(false, $"timed out waiting for battle actors (level={s.World.Level} pending={world.ModelsPending} posed={world.Posed.Models} bw={s.Menus.BattleWindow})");
                return;
            }
            if (!s.World.Battle || s.World.Level.StartsWith("/map/", StringComparison.OrdinalIgnoreCase)) return;
            if (world.ModelsPending != 0 || world.Posed.Models == 0) return;

            var view = BattleData.Shared.View;
            if (!view.InBattle || s.Menus.BattleWindow == 0 || view.ActingActor != BattleView.NoActor) return;
            _partyBattler = -1;
            _monsterBattler = -1;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                if (b.Slot < 0) continue;
                if (!b.Monster && _partyBattler < 0 && world.ActorRoot((ushort)b.Slot) != null)
                {
                    _partyBattler = b.Index;
                    _partySlot = (ushort)b.Slot;
                }
                else if (b.Monster && _monsterBattler < 0 && world.ActorRoot((ushort)b.Slot) != null)
                {
                    _monsterBattler = b.Index;
                    _monsterSlot = (ushort)b.Slot;
                }
            }
            if (_partyBattler < 0 || _monsterBattler < 0) return;

            Debug.Log($"ffx selftest status-tint: ready level={s.World.Level} party=#{_partyBattler}(slot={_partySlot}) monster=#{_monsterBattler}(slot={_monsterSlot})");
            if (_mode == "natural")
            {
                _step = Step.WaitNaturalZombie;
                _stepSince = now;
                ResetSampleWindow();
            }
            else if (_mode == "spell")
            {
                _step = Step.WaitSpellTint;
                _stepSince = now;
                _spellPeakTint = Vector3.one;
                _spellPeakDelta = 0f;
                _spellShotTaken = false;
            }
            else
            {
                _caseIndex = 0;
                _caseApplied = false;
                _step = Step.RunCase;
                _stepSince = now;
            }
        }

        private void TickRunCase(Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            var c = Cases[_caseIndex];
            if (!_caseApplied)
            {
                _caseApplied = true;
                ResetSampleWindow();
                _stepSince = now;
                if (!TrySetStatus(game, _partyBattler, c.Status1, c.Stone, c.Status2, out var err))
                {
                    Finish(false, err);
                    return;
                }
                if (c.IncludeMonster && _monsterBattler >= 0)
                    TrySetStatus(game, _monsterBattler, c.Status1, c.Stone, c.Status2, out _);
                Debug.Log($"ffx selftest status-tint: applied case={c.Name} to party=#{_partyBattler}(slot={_partySlot})");
                return;
            }

            // Wait 0.25s for the boundary job to switch statuses so min/max never catch a stale frame of the previous case.
            if (now - _stepSince < 0.25) return;

            Vector3 raw = world.StoneLook.RawTintOf(_partySlot);
            _minTint = Vector3.Min(_minTint, raw);
            _maxTint = Vector3.Max(_maxTint, raw);
            if (raw.x <= 0.65f && raw.y >= 0.95f && raw.z <= 0.65f) _sawGreenSample = true;
            if (raw.x >= 0.95f && raw.y <= 0.65f && raw.z <= 0.65f) _sawRedSample = true;
            if (c.IncludeMonster && _monsterBattler >= 0)
                _monsterMinTint = Vector3.Min(_monsterMinTint, world.StoneLook.RawTintOf(_monsterSlot));
            _tintSamples++;

            // Collect at least 1.85s (2.55s for alternating zombie-berserk so both 32-update cycles complete).
            double need = c.Name == "zombie-berserk" ? 2.55 : 1.85;
            if (now - _stepSince < need) return;

            bool ok = ValidateCase(c, _minTint, _maxTint, world.StoneLook.RawIsPetrified(_partySlot), _sawGreenSample, _sawRedSample, out string detail);
            string monsterInfo = c.IncludeMonster && _monsterBattler >= 0
                ? $" monsterMin=({_monsterMinTint.x:F3},{_monsterMinTint.y:F3},{_monsterMinTint.z:F3})"
                : "";
            string summary = $"{c.Name}: min=({_minTint.x:F3},{_minTint.y:F3},{_minTint.z:F3}) max=({_maxTint.x:F3},{_maxTint.y:F3},{_maxTint.z:F3}) slots={world.StoneLook.TintSlotCount}{monsterInfo}";
            Debug.Log($"ffx selftest status-tint: {summary} ({detail})");
            if (!ok)
            {
                Finish(false, $"case {c.Name} failed: {detail} ({summary})");
                return;
            }
            if (c.IncludeMonster && _monsterBattler >= 0 && _monsterMinTint.x > 0.70f)
            {
                Finish(false, $"monster zombie tint did not pulse green ({summary})");
                return;
            }
            _caseSummaries.Add(summary);

            if (_shotDir != null && (c.Name == "zombie" || c.Name == "berserk" || c.Name == "curse"))
            {
                _step = Step.CaptureShots;
                _shotStage = 0;
                _shotWait = 2;
                _stepSince = now;
            }
            else
            {
                AdvanceAfterCase(game, now);
            }
        }

        private void TickCaptureShots(Snapshot s, StateView3D world, double now)
        {
            var c = Cases[_caseIndex];
            if (now - _stepSince > 15.0)
            {
                Finish(false, $"timed out capturing shots for {c.Name} at stage {_shotStage}");
                return;
            }
            if (_shotWait > 0) { _shotWait--; return; }

            // Stages:
            // 0: Remastered close-up at trough
            // 1: Remastered close-up at peak (zombie only)
            // 2: Remastered wide at trough (zombie only)
            // 3: Classic close-up at trough
            // 4: Classic close-up at peak (zombie only)
            // 5: Classic wide at trough (zombie only)
            bool fullSet = c.Name == "zombie";
            if (!fullSet && (_shotStage == 1 || _shotStage == 2 || _shotStage == 4 || _shotStage == 5))
            {
                _shotStage++;
                return;
            }
            if (_shotStage >= 6)
            {
                world.CloseUp = null;
                _cameraWasCloseUp = false;
                LiveLook.Set(false, "status-tint-selftest");
                if (_wantClip && c.Name == "zombie" && !_expectDisabled)
                {
                    _clipLook = 0;
                    _clipBuffer.Clear();
                    _step = Step.CaptureClip;
                    _stepSince = now;
                    return;
                }
                AdvanceAfterCase(GameHost.Instance!.Game!, now);
                return;
            }

            bool classic = _shotStage >= 3;
            bool wide = _shotStage == 2 || _shotStage == 5;
            bool wantPeak = _shotStage == 1 || _shotStage == 4;

            if (LiveLook.Classic != classic)
            {
                LiveLook.Set(classic, "status-tint-selftest");
                _shotWait = 3;
                return;
            }
            bool wantCloseUp = !wide;
            if (wantCloseUp)
                SetCloseUp(world, _partySlot);
            else
                world.CloseUp = null;
            if (wantCloseUp != _cameraWasCloseUp)
            {
                _cameraWasCloseUp = wantCloseUp;
                _shotWait = 2;
                return;
            }

            Vector3 raw = world.StoneLook.RawTintOf(_partySlot);
            bool atPhase = wantPeak ? IsNearPeak(raw) : IsNearTrough(c.Name, raw);
            if (!atPhase && (now - _stepSince) < 2.2) return;

            string tag = _expectDisabled ? "before-" : "";
            string look = classic ? "classic" : "remastered";
            string phase = wide ? "wide" : (wantPeak ? "peak" : "trough");
            string file = $"{tag}{c.Name}-{look}-{phase}.png";
            Debug.Log($"ffx selftest status-tint: capturing {file} raw=({raw.x:F3},{raw.y:F3},{raw.z:F3})");
            StartCoroutine(CaptureOne(file, () =>
            {
                _shotStage++;
                _shotWait = 2;
                _stepSince = Time.realtimeSinceStartupAsDouble;
            }));
        }

        private void TickCaptureClip(Interop.FfxGame game, Snapshot s, StateView3D world)
        {
            if (_clipLook >= 2)
            {
                world.CloseUp = null;
                LiveLook.Set(false, "status-tint-selftest");
                game.SetSpeed(1f);
                AdvanceAfterCase(game, Time.realtimeSinceStartupAsDouble);
                return;
            }

            bool classic = _clipLook == 1;
            if (LiveLook.Classic != classic)
            {
                LiveLook.Set(classic, "status-tint-selftest");
                SetCloseUp(world, _partySlot);
                game.SetSpeed(_clipSpeed);
                _shotWait = 5;
                return;
            }
            if (_shotWait > 0) { _shotWait--; return; }
            SetCloseUp(world, _partySlot);

            StartCoroutine(CaptureClipFrame(classic ? "classic" : "remastered"));
        }

        private IEnumerator CaptureClipFrame(string look)
        {
            _busy = true;
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null) _clipBuffer.Add(tex);

            if (_clipBuffer.Count >= _clipFrames)
            {
                string subdir = Path.Combine(_shotDir!, $"clip-zombie-{look}");
                Directory.CreateDirectory(subdir);
                for (int i = 0; i < _clipBuffer.Count; i++)
                {
                    var t = _clipBuffer[i];
                    var path = Path.Combine(subdir, $"frame-{i:D3}.png");
                    WriteOpaquePng(t, path);
                    UnityEngine.Object.Destroy(t);
                }
                Debug.Log($"ffx selftest status-tint: saved {_clipBuffer.Count} clip frames to {subdir}");
                _clipBuffer.Clear();
                _clipLook++;
                _shotWait = 4;
            }
            _busy = false;
        }

        private void AdvanceAfterCase(Interop.FfxGame game, double now)
        {
            // Clear monster if we tinted it on Zombie.
            if (Cases[_caseIndex].IncludeMonster && _monsterBattler >= 0)
                TrySetStatus(game, _monsterBattler, 0, 0, 0, out _);

            if (_expectDisabled)
            {
                // Before-mode only needs Zombie stills + verification that applied tint stays neutral.
                Finish(true, $"disabled diagnostic verified ({string.Join("; ", _caseSummaries)})");
                return;
            }

            _caseIndex++;
            if (_caseIndex < Cases.Length)
            {
                _caseApplied = false;
                _step = Step.RunCase;
                _stepSince = now;
                return;
            }

            // Re-apply Zombie and verify sub-update smoothness across ×1, ×2, ×4.
            if (!TrySetStatus(game, _partyBattler, 0x0002, 0, 0x0000, out var err))
            {
                Finish(false, err);
                return;
            }
            _speedIndex = 0;
            _speedFrames = 0;
            _speedSmoothFrames = 0;
            _speedMaxJump = 0f;
            _speedHasLast = false;
            _speedSince = now;
            game.SetSpeed(SpeedsToVerify[0]);
            _step = Step.VerifySpeeds;
            _stepSince = now;
        }

        private void TickVerifySpeeds(GameHost host, Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            float spd = SpeedsToVerify[_speedIndex];
            float blend = Mathf.Clamp01(host.View.Alpha);
            world.StoneLook.Evaluate(_partySlot, inBattle: true, classic: false, blend: blend, cut: host.View.Cut,
                invScale: 1f, out _, out _, out var evaluated);

            if (_speedHasLast)
            {
                float jump = Mathf.Abs(evaluated.x - _speedLastTint.x);
                if (jump > _speedMaxJump) _speedMaxJump = jump;
                float maxStep = Mathf.Max(0.08f, 0.03f * spd);
                if (jump > 1e-4f && jump < maxStep) _speedSmoothFrames++;
            }
            _speedLastTint = evaluated;
            _speedHasLast = true;
            _speedFrames++;

            // Observe ~1.2s real time per speed.
            if (now - _speedSince < 1.2) return;

            string line = $"x{spd:0}: frames={_speedFrames} smoothSteps={_speedSmoothFrames} maxJump={_speedMaxJump:F4}";
            Debug.Log($"ffx selftest status-tint: speed {line}");
            _speedSummaries.Add(line);
            if (_speedSmoothFrames < 4)
            {
                Finish(false, $"pulse not smoothly interpolated at {spd}x ({line})");
                return;
            }

            _speedIndex++;
            if (_speedIndex < SpeedsToVerify.Length)
            {
                game.SetSpeed(SpeedsToVerify[_speedIndex]);
                _speedFrames = 0;
                _speedSmoothFrames = 0;
                _speedMaxJump = 0f;
                _speedHasLast = false;
                _speedSince = now;
                return;
            }

            // Return to 1x and clear all statuses to verify neutral return.
            game.SetSpeed(1f);
            TrySetStatus(game, _partyBattler, 0, 0, 0, out _);
            if (_monsterBattler >= 0) TrySetStatus(game, _monsterBattler, 0, 0, 0, out _);
            _step = Step.VerifyCure;
            _stepSince = now;
        }

        private void TickVerifyCure(Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            Vector3 raw = world.StoneLook.RawTintOf(_partySlot);
            bool neutral = Mathf.Abs(raw.x - 1f) < 1e-3f && Mathf.Abs(raw.y - 1f) < 1e-3f && Mathf.Abs(raw.z - 1f) < 1e-3f
                && world.StoneLook.TintSlotCount == 0;
            if (neutral && now - _stepSince > 0.4)
            {
                Finish(true, $"cases=[{string.Join("; ", _caseSummaries)}] speeds=[{string.Join(", ", _speedSummaries)}] cure=neutral");
                return;
            }
            if (now - _stepSince > 5.0)
            {
                Finish(false, $"status tint did not clear after cure (raw=({raw.x:F3},{raw.y:F3},{raw.z:F3}), slots={world.StoneLook.TintSlotCount})");
            }
        }

        private void TickWaitNaturalZombie(GameHost host, Snapshot s, StateView3D world, double now)
        {
            if (now - _stepSince > 90.0)
            {
                Finish(false, "timed out waiting for monster to naturally inflict Zombie");
                return;
            }

            // Scan all party battlers for a natural green Zombie pulse.
            var view = BattleData.Shared.View;
            for (int i = 0; i < view.BattlerCount; i++)
            {
                var b = view.Battlers[i];
                if (b.Monster || b.Slot < 0) continue;
                ushort slot = (ushort)b.Slot;
                Vector3 raw = world.StoneLook.RawTintOf(slot);
                if (raw.x < 0.72f && raw.y > 0.96f && raw.z < 0.72f)
                {
                    _partyBattler = b.Index;
                    _partySlot = slot;
                    _minTint = Vector3.Min(_minTint, raw);
                    _maxTint = Vector3.Max(_maxTint, raw);
                    _tintSamples++;
                    Debug.Log($"ffx selftest status-tint: natural Zombie detected on battler #{b.Index} slot={slot} raw=({raw.x:F3},{raw.y:F3},{raw.z:F3})");
                    _step = Step.CaptureNatural;
                    _shotStage = 0;
                    _shotWait = 2;
                    _stepSince = now;
                    return;
                }
            }

            // Defend so monsters act rapidly.
            var m = s.Menus;
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor)
            {
                if (now >= _nextTap && s.Messages.Count > 0 && SelfTestInput.TapIfIdle(host, Confirm, 1))
                {
                    _tapAt = s.Update;
                    _nextTap = now + 0.5;
                }
                return;
            }
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;
            if (SelfTestInput.TapIfIdle(host, Triangle, 1))
            {
                _tapAt = s.Update;
                _nextTap = now + 0.35;
            }
        }

        private void TickCaptureNatural(Snapshot s, StateView3D world, double now)
        {
            Vector3 raw = world.StoneLook.RawTintOf(_partySlot);
            _minTint = Vector3.Min(_minTint, raw);
            _maxTint = Vector3.Max(_maxTint, raw);

            if (_shotDir == null)
            {
                if (now - _stepSince > 1.5 && _minTint.x <= 0.65f && _maxTint.x >= 0.92f)
                    Finish(true, $"natural Zombie verified on slot={_partySlot} min=({_minTint.x:F3},{_minTint.y:F3},{_minTint.z:F3}) max=({_maxTint.x:F3},{_maxTint.y:F3},{_maxTint.z:F3})");
                else if (now - _stepSince > 6.0)
                    Finish(false, $"natural Zombie pulse incomplete min=({_minTint.x:F3},{_minTint.y:F3},{_minTint.z:F3}) max=({_maxTint.x:F3},{_maxTint.y:F3},{_maxTint.z:F3})");
                return;
            }

            if (_shotWait > 0) { _shotWait--; return; }
            if (_shotStage >= 3)
            {
                world.CloseUp = null;
                _cameraWasCloseUp = false;
                LiveLook.Set(false, "status-tint-selftest");
                Finish(true, $"natural Zombie verified & captured on slot={_partySlot} min=({_minTint.x:F3},{_minTint.y:F3},{_minTint.z:F3}) max=({_maxTint.x:F3},{_maxTint.y:F3},{_maxTint.z:F3})");
                return;
            }

            // Wait for any active enemy attack animation to finish before snapping natural Zombie shots,
            // resetting the trough timer once the action finishes so we still capture a real trough.
            if (BattleData.Shared.View.ActingActor != BattleView.NoActor && (now - _stepSince) < 4.0)
            {
                _naturalWaitingAction = true;
                return;
            }
            if (_naturalWaitingAction)
            {
                _naturalWaitingAction = false;
                _stepSince = now;
            }

            // 0 = remastered close-up trough, 1 = remastered wide trough, 2 = classic close-up trough
            bool classic = _shotStage == 2;
            bool wide = _shotStage == 1;
            if (LiveLook.Classic != classic)
            {
                LiveLook.Set(classic, "status-tint-selftest");
                _shotWait = 3;
                return;
            }
            bool wantCloseUp = !wide;
            if (wantCloseUp) SetCloseUp(world, _partySlot);
            else world.CloseUp = null;
            if (wantCloseUp != _cameraWasCloseUp)
            {
                _cameraWasCloseUp = wantCloseUp;
                _shotWait = 2;
                return;
            }

            if (!IsNearTrough("zombie", raw) && (now - _stepSince) < 2.2) return;
            string file = _shotStage == 0 ? "natural-zombie-remastered-trough.png"
                : _shotStage == 1 ? "natural-zombie-remastered-wide.png"
                : "natural-zombie-classic-trough.png";
            StartCoroutine(CaptureOne(file, () =>
            {
                _shotStage++;
                _shotWait = 2;
                _stepSince = Time.realtimeSinceStartupAsDouble;
            }));
        }

        private void TickWaitSpellTint(GameHost host, Snapshot s, StateView3D world, double now)
        {
            if (now - _stepSince > 45.0)
            {
                Finish(false, $"timed out waiting for spell/action Ch_SetShadeCol tint (peakDelta={_spellPeakDelta:F3})");
                return;
            }
            var view = BattleData.Shared.View;
            if (world.StoneLook.TintSlotCount > 0)
            {
                ushort bestSlot = 0;
                Vector3 bestTint = Vector3.one;
                float bestDelta = 0f;
                for (int i = 0; i < view.BattlerCount; i++)
                {
                    var b = view.Battlers[i];
                    if (b.Slot < 0) continue;
                    ushort slot = (ushort)b.Slot;
                    Vector3 raw = world.StoneLook.RawTintOf(slot);
                    float d = Mathf.Max(Mathf.Abs(raw.x - 1f), Mathf.Max(Mathf.Abs(raw.y - 1f), Mathf.Abs(raw.z - 1f)));
                    if (d > bestDelta) { bestDelta = d; bestSlot = slot; bestTint = raw; }
                }
                if (bestDelta > 0.08f)
                {
                    _spellSlot = bestSlot;
                    _spellPeakTint = bestTint;
                    _spellPeakDelta = bestDelta;
                    Debug.Log($"ffx selftest status-tint: spell/action shade tint slot={bestSlot} rgb=({bestTint.x:F3},{bestTint.y:F3},{bestTint.z:F3}) delta={bestDelta:F3}");
                    if (_shotDir != null && !_spellShotTaken)
                    {
                        _spellShotTaken = true;
                        StartCoroutine(CaptureOne("spell-shade-remastered.png", () =>
                        {
                            _step = Step.VerifySpellReturn;
                            _stepSince = Time.realtimeSinceStartupAsDouble;
                        }));
                    }
                    else
                    {
                        _step = Step.VerifySpellReturn;
                        _stepSince = now;
                    }
                    return;
                }
            }

            // Defend so enemies (e.g. Water Flan casting Water) trigger spell shade tints without status setup.
            var m = s.Menus;
            if (m.BattleWindow == 0 || view.ActingActor != BattleView.NoActor)
            {
                if (now >= _nextTap && s.Messages.Count > 0 && SelfTestInput.TapIfIdle(host, Confirm, 1))
                {
                    _tapAt = s.Update;
                    _nextTap = now + 0.5;
                }
                return;
            }
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 5) return;
            if (SelfTestInput.TapIfIdle(host, Triangle, 1))
            {
                _tapAt = s.Update;
                _nextTap = now + 0.35;
            }
        }

        private void TickVerifySpellReturn(StateView3D world, double now)
        {
            Vector3 raw = world.StoneLook.RawTintOf(_spellSlot);
            bool neutral = Mathf.Abs(raw.x - 1f) < 1e-3f && Mathf.Abs(raw.y - 1f) < 1e-3f && Mathf.Abs(raw.z - 1f) < 1e-3f
                && world.StoneLook.TintSlotCount == 0;
            if (neutral && now - _stepSince > 0.25)
            {
                Finish(true, $"spell shade tint verified slot={_spellSlot} peak=({_spellPeakTint.x:F3},{_spellPeakTint.y:F3},{_spellPeakTint.z:F3}) returned=neutral");
                return;
            }
            if (now - _stepSince > 8.0)
            {
                Finish(false, $"spell shade tint did not return to neutral (slot={_spellSlot} raw=({raw.x:F3},{raw.y:F3},{raw.z:F3}) slots={world.StoneLook.TintSlotCount})");
            }
        }

        private void ResetSampleWindow()
        {
            _minTint = new Vector3(2f, 2f, 2f);
            _maxTint = Vector3.zero;
            _monsterMinTint = new Vector3(2f, 2f, 2f);
            _sawGreenSample = false;
            _sawRedSample = false;
            _tintSamples = 0;
        }

        private static bool ValidateCase(StatusCase c, Vector3 min, Vector3 max, bool petrified, bool sawGreen, bool sawRed, out string detail)
        {
            switch (c.Name)
            {
                case "zombie":
                    if (min.x <= 0.62f && min.z <= 0.62f && min.y >= 0.96f && max.x >= 0.93f)
                    { detail = "green pulse verified"; return true; }
                    detail = "expected green trough (<=0.62, ~1.0, <=0.62) and peak (>=0.93)";
                    return false;
                case "berserk":
                    if (min.y <= 0.62f && min.z <= 0.62f && min.x >= 0.96f && max.y >= 0.93f)
                    { detail = "red pulse verified"; return true; }
                    detail = "expected red trough (~1.0, <=0.62, <=0.62) and peak (>=0.93)";
                    return false;
                case "zombie-berserk":
                    if (sawRed && sawGreen && max.x >= 0.93f && max.y >= 0.93f)
                    { detail = "alternating berserk-red + zombie-green wave verified"; return true; }
                    detail = $"expected both red and green alternating troughs (sawRed={sawRed}, sawGreen={sawGreen})";
                    return false;
                case "curse":
                    if (min.x <= 0.25f && min.y <= 0.25f && min.z <= 0.25f && max.x >= 0.93f)
                    { detail = "dark pulse verified"; return true; }
                    detail = "expected dark trough (<=0.25) and peak (>=0.93)";
                    return false;
                case "zombie-petrify":
                    if (petrified && min.x >= 0.96f && min.y >= 0.96f && min.z >= 0.96f)
                    { detail = "petrify-over-zombie priority verified (stone active, neutral tint)"; return true; }
                    detail = $"expected stone=true and neutral tint (>=0.96), got stone={petrified}";
                    return false;
                default:
                    detail = "unknown case";
                    return false;
            }
        }

        private static bool IsNearTrough(string name, Vector3 raw) => name switch
        {
            "zombie" => raw.x <= 0.60f && raw.z <= 0.60f,
            "berserk" => raw.y <= 0.60f && raw.z <= 0.60f,
            "curse" => raw.x <= 0.22f && raw.y <= 0.22f && raw.z <= 0.22f,
            _ => true,
        };

        private static bool IsNearPeak(Vector3 raw) => raw.x >= 0.94f && raw.y >= 0.94f && raw.z >= 0.94f;

        private static bool TrySetStatus(Interop.FfxGame game, int actor, ushort s1, byte stone, ushort s2, out string err)
        {
#if !FFXU_RELEASE
            if (actor >= 0 && game.DevSetBattleStatus((uint)actor, s1, stone, s2))
            {
                err = "";
                return true;
            }
            err = $"DevSetBattleStatus({actor}, {s1:X4}, {stone}, {s2:X4}) failed (refused or game stopped)";
            return false;
#else
            err = "DevSetBattleStatus is compiled out in release builds";
            return false;
#endif
        }

        private static void SetCloseUp(StateView3D world, ushort slot)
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
                    center = bounds.center + Vector3.up * 1.2f;
                    dist = Mathf.Clamp(bounds.extents.magnitude * 2.45f, 18f, 56f);
                }
            }
            Vector3 front = -root.forward;
            front.y = 0f;
            if (front.sqrMagnitude < 1e-3f) front = Vector3.forward;
            front.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, front).normalized;
            Vector3 dir = (front * 0.88f + side * 0.46f).normalized;
            world.CloseUp = (center + dir * dist + Vector3.up * (dist * 0.14f), center);
            world.CloseUpFov = 30f;
        }

        private IEnumerator CaptureOne(string filename, Action after)
        {
            _busy = true;
            yield return new WaitForEndOfFrame();
            if (_shotDir != null)
            {
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null)
                {
                    var path = Path.Combine(_shotDir, filename);
                    WriteOpaquePng(tex, path);
                    UnityEngine.Object.Destroy(tex);
                    Debug.Log($"ffx selftest status-tint: saved {path}");
                }
            }
            _busy = false;
            after();
        }

        private static void WriteOpaquePng(Texture2D src, string path)
        {
            // Subtractive-blend status VFX (e.g. Zombie/Berserk dark smoke) can reduce swapchain alpha
            // below 1; force opaque alpha so the saved PNG matches the display output.
            var pixels = src.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
                pixels[i].a = 255;
            src.SetPixels32(pixels);
            File.WriteAllBytes(path, src.EncodeToPNG());
        }

        private static void HideOverlays()
        {
            foreach (var o in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            for (int i = 0; i < _clipBuffer.Count; i++) UnityEngine.Object.Destroy(_clipBuffer[i]);
            _clipBuffer.Clear();
            if (StateView3D.Instance is { } world) world.CloseUp = null;
            LiveLook.Set(false, "status-tint-selftest");
            Debug.Log($"ffx selftest status-tint: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
