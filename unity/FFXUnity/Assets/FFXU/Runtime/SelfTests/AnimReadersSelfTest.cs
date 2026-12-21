// FFXU (lane B173, anim-readers-2): live self-test exercising every §2.3 reader on replacement models
// (--selftest-anim-readers): ragdoll death/get-up with held weapon, CTB portraits, pyreflies via BodySampler,
// and field cloth/hair chains, with screenshots and RigReadAudit summary. Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B173 check (<c>--selftest-anim-readers</c>):
    /// <list type="bullet">
    /// <item>Battle mode (default, with <c>--devsave=12 --battle=34,0,0 --anim-standin=all</c>): verifies CTB portraits
    /// framing the stand-ins' heads, triggers a drawing-only pyrefly burst sampled from a stand-in's <see cref="IRigView"/>,
    /// KOs Tidus (drawing-only) for a ragdoll fall with held weapon and revives him for get-up/hand-back, saves stills,
    /// and logs <see cref="RigReadAudit.Summary"/>.</item>
    /// <item>Field mode (<c>--anim-readers-field</c>, with <c>--devsave=7 --anim-standin=all</c>): walks the stand-in
    /// leader to verify hair/cloth chains in <c>Physics</c> and <c>Game</c> modes, zero unmatched PS2 cloth warnings,
    /// ground shadows and camera eye via <see cref="IRigView"/>, saves stills, and logs <see cref="RigReadAudit.Summary"/>.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(215)]
    internal sealed class AnimReadersSelfTest : MonoBehaviour
    {
        private enum BattleStep { Field, WaitBattle, Portraits, Pyreflies, RagdollFall, RagdollReturn, Done }
        private enum FieldStep { WaitField, WalkPhysics, WalkGame, Done }

        private bool _fieldMode;
        private BattleStep _bStep;
        private FieldStep _fStep;
        private readonly SelfTestProgress _stall = new("AnimReaders");
        private double _started, _since;
        private uint _lastUpdate;
        private int _motion;
        private string? _shotDir;
        private string _battle = "34,0,0";
        private string _party = "01000405ff020306";
        private bool _finish, _shotPending;
        private int _pyreflyPoints;
        private float _maxClothAnglePhysics, _maxClothAngleGame;
        private bool _ragdollFell, _ragdollReturned;
        private string _portraitDesc = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-anim-readers"))
                new GameObject("AnimReaders check").AddComponent<AnimReadersSelfTest>();
        }

        private void Awake()
        {
            _fieldMode = GameSettings.Flag("anim-readers-field");
            string? dir = GameSettings.Arg("anim-readers-shots");
            _shotDir = dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            _battle = GameSettings.Arg("battle") ?? "34,0,0";
            _party = GameSettings.Arg("party") ?? "01000405ff020306";
            _started = _since = Time.realtimeSinceStartupAsDouble;
            if (!_fieldMode) RagdollDirector.Forced = true;
            RigReadAudit.Reset();
        }

        private void LateUpdate()
        {
            if (_finish || _shotPending || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            { Finish(false, $"timed out at {(_fieldMode ? _fStep.ToString() : _bStep.ToString())}"); return; }
            if (host.Game is not { } game || host.View.Current is not { } s || StateView3D.Instance is not { } world) return;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _motion++; }
            if (_stall.Check(now, _fieldMode ? (int)_fStep : (int)_bStep, _motion, $"update {s.Update}"))
            { Finish(false, _stall.Message); return; }

            if (_fieldMode) TickField(host, s, world, now);
            else TickBattle(host, game, s, world, now);
        }

        private void TickField(GameHost host, Snapshot s, StateView3D world, double now)
        {
            switch (_fStep)
            {
                case FieldStep.WaitField:
                    if (s.World.Battle || !s.World.PlayerControl || world.MapLevel != s.World.Level
                        || world.Posed.Models == 0 || world.ModelsPending != 0
                        || !WarpWait.HoldsClear(host)) { _since = now; break; } // lane B588: not in a held room
                    if (now - _since < 1.5) break;
                    ClothModes.SetOverrideForTest(ClothMode.Physics);
                    _fStep = FieldStep.WalkPhysics;
                    _since = now;
                    break;

                case FieldStep.WalkPhysics:
                {
                    double elapsed = now - _since;
                    float dirX = elapsed < 1.0 ? 1f : elapsed < 2.0 ? -1f : 0.7f;
                    float dirY = elapsed < 1.5 ? 0.6f : -0.6f;
                    GameInput.SyntheticStick = new Vector2(dirX, dirY);
                    SampleFieldClothAngles(world, ref _maxClothAnglePhysics);
                    if (elapsed >= 2.2)
                    {
                        GameInput.SyntheticStick = Vector2.zero;
                        StartCoroutine(CaptureAndContinue("field-cloth-physics", () =>
                        {
                            ClothModes.SetOverrideForTest(ClothMode.Game);
                            _fStep = FieldStep.WalkGame;
                            _since = Time.realtimeSinceStartupAsDouble;
                        }));
                    }
                    break;
                }

                case FieldStep.WalkGame:
                {
                    double elapsed = now - _since;
                    float dirX = elapsed < 0.8 ? -1f : 1f;
                    GameInput.SyntheticStick = new Vector2(dirX, 0.5f);
                    SampleFieldClothAngles(world, ref _maxClothAngleGame);
                    if (elapsed >= 1.8)
                    {
                        GameInput.SyntheticStick = Vector2.zero;
                        int unmatched = EffectsRuntime.Instance?.Cloth.Shown.Unmatched ?? 0;
                        StartCoroutine(CaptureAndContinue("field-cloth-game", () =>
                        {
                            ClothModes.ResetForTest();
                            _fStep = FieldStep.Done;
                            bool ok = RigReadAudit.ClothChainUpdates > 0 && _maxClothAnglePhysics > 0.5f && unmatched == 0;
                            Finish(ok, FormattableString.Invariant(
                                $"field cloth physicsMax={_maxClothAnglePhysics:F1}deg gameMax={_maxClothAngleGame:F1}deg unmatched={unmatched}; {RigReadAudit.Summary()}"));
                        }));
                    }
                    break;
                }
            }
        }

        private static void SampleFieldClothAngles(StateView3D world, ref float best)
        {
            float cur = world.MaxReplacementClothAngleDeg();
            if (cur > best) best = cur;
        }

        private void TickBattle(GameHost host, Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            switch (_bStep)
            {
                case BattleStep.Field:
                    if (s.World.Battle) { _bStep = BattleStep.WaitBattle; _since = now; break; }
                    if (!s.World.PlayerControl || world.MapLevel != s.World.Level
                        || world.Posed.Models == 0 || world.ModelsPending != 0) { _since = now; break; }
                    if (now - _since < 1.2) break;
                    var parts = _battle.Split(',');
                    if (_party.Length == 16)
                    {
                        var party = new byte[8];
                        for (int i = 0; i < 8; i++) party[i] = Convert.ToByte(_party.Substring(2 * i, 2), 16);
                        game.SetBattleParty(party);
                    }
                    if (!game.RequestBattle(int.Parse(parts[0], CultureInfo.InvariantCulture),
                        int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)))
                    { Finish(false, "cannot queue battle"); break; }
                    _bStep = BattleStep.WaitBattle;
                    _since = now;
                    break;

                case BattleStep.WaitBattle:
                    if (!s.World.Battle || world.MapLevel != s.World.Level || world.ModelsPending != 0 || s.Menus.BattleWindow == 0)
                    { _since = now; break; }
                    if (now - _since < 2.0) break;
                    _bStep = BattleStep.Portraits;
                    _since = now;
                    break;

                case BattleStep.Portraits:
                {
                    if (BattleHudView.Current?.Portraits is { } portraits)
                    {
                        _portraitDesc = portraits.Describe();
                        if (_shotDir != null)
                        {
                            Directory.CreateDirectory(_shotDir);
                            portraits.Save(Path.Combine(_shotDir, "portraits-atlas.png"));
                        }
                    }
                    StartCoroutine(CaptureAndContinue("battle-portraits", () =>
                    {
                        _bStep = BattleStep.Pyreflies;
                        _since = Time.realtimeSinceStartupAsDouble;
                    }));
                    break;
                }

                case BattleStep.Pyreflies:
                {
                    if (_pyreflyPoints == 0)
                    {
                        var tidus = BattleHudView.ActorOf(s, 0);
                        var pyre = EffectReplacements.Find(EffectReplacements.DeathKey) as PyreSmoke;
                        var cam = UnityEngine.Camera.main ?? Ui.Camera;
                        if (tidus != null && pyre != null && cam != null)
                        {
                            _pyreflyPoints = pyre.TriggerFromRig(tidus.Slot, cam, 13u);
                            Debug.Log($"ffx selftest anim-readers: pyreflies triggered on stand-in {tidus.Model}#{tidus.Slot} ({_pyreflyPoints} surface points)");
                            _since = now;
                        }
                        else if (now - _since > 4.0)
                        {
                            Finish(false, $"pyreflies unavailable (tidus={tidus != null} pyre={pyre != null} cam={cam != null})");
                        }
                        break;
                    }
                    if (now - _since < 0.60) break;
                    StartCoroutine(CaptureAndContinue("battle-pyreflies", () =>
                    {
                        RagdollDirector.SimulatedKo = 1u << 0; // drawing-only KO of Tidus (battler 0)
                        _bStep = BattleStep.RagdollFall;
                        _since = Time.realtimeSinceStartupAsDouble;
                    }));
                    break;
                }

                case BattleStep.RagdollFall:
                {
                    var director = RagdollDirector.Instance;
                    RagdollBody? body = null;
                    if (director != null)
                        foreach (var b in director.Bodies) if (b.Battler == 0) { body = b; break; }
                    if (body == null)
                    {
                        if (now - _since > 6.0) Finish(false, "no ragdoll made for stand-in KO");
                        break;
                    }
                    _ragdollFell = true;
                    if (now - _since < 2.8) break;
                    StartCoroutine(CaptureAndContinue("battle-ragdoll-lying", () =>
                    {
                        RagdollDirector.SimulatedKo = 0; // revive -> get up and hand back
                        _bStep = BattleStep.RagdollReturn;
                        _since = Time.realtimeSinceStartupAsDouble;
                    }));
                    break;
                }

                case BattleStep.RagdollReturn:
                {
                    var director = RagdollDirector.Instance;
                    RagdollBody? body = null;
                    if (director != null)
                        foreach (var b in director.Bodies) if (b.Battler == 0) { body = b; break; }
                    if (body != null && now - _since < 8.0) break;
                    _ragdollReturned = body == null && (director?.Returns ?? 0) > 0;
                    StartCoroutine(CaptureAndContinue("battle-ragdoll-back", () =>
                    {
                        _bStep = BattleStep.Done;
                        bool ok = _ragdollFell && _ragdollReturned
                            && RigReadAudit.RagdollModelsMapped > 0
                            && RigReadAudit.RagdollGripsMapped > 0
                            && RigReadAudit.PortraitHeadsMapped > 0
                            && RigReadAudit.BodySamplersMapped > 0
                            && _pyreflyPoints > 0;
                        Finish(ok, $"portraits=[{_portraitDesc}] pyreflies={_pyreflyPoints} fell={_ragdollFell} returned={_ragdollReturned} handBack={director?.LastHandBack:F2} weaponJump={director?.LastHandBackWeapon:F2}; {RigReadAudit.Summary()}");
                    }));
                    break;
                }
            }
        }

        private IEnumerator CaptureAndContinue(string name, Action next)
        {
            _shotPending = true;
            yield return new WaitForEndOfFrame();
            if (_shotDir != null)
            {
                Directory.CreateDirectory(_shotDir);
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null)
                {
                    File.WriteAllBytes(Path.Combine(_shotDir, name + ".png"), tex.EncodeToPNG());
                    Destroy(tex);
                }
            }
            _shotPending = false;
            next();
        }

        private void Finish(bool ok, string detail)
        {
            if (_finish) return;
            _finish = true;
            RagdollDirector.SimulatedKo = 0;
            RagdollDirector.Forced = null;
            GameInput.SyntheticStick = Vector2.zero;
            ClothModes.ResetForTest();
            Debug.Log($"ffx selftest anim-readers: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
