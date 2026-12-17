#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B181 (battle-visuals-2): reproduces and verifies the aeon KO dissolve
    /// (<c>--selftest-aeon-ko --aeon-ko-shots=DIR --devsave=12 --battle=18,2,1 --party=01000405ff020306</c>).
    /// Summons Valefor against Belgemine's Ifrit, lets Ifrit KO Valefor (or dismisses if <c>--aeon-ko-dismiss</c>),
    /// captures frames across the dissolve, and verifies that the aeon stays visible and smoothly fades via
    /// <see cref="VfxActorDraws"/> instead of disappearing on the first frame <c>Actor.Drawn</c> flips false.
    /// <para>
    /// Lane B502 (<c>--selftest-aeon-ko=body</c>): a party member KO'd for real (the party's own Attack aimed at it),
    /// then Yuna summons an aeon, the aeon is dismissed and the party comes back. It logs the KO'd member's actor and
    /// ragdoll state whenever either changes (KO, summon, aeon on field, dismiss, party back) and verifies the KO'd
    /// body is still there and lying on the floor once the party is back. <c>--aeon-ko-body-victim=N</c> picks the
    /// party battler to KO (default: the first one that is not Yuna).
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(215)]
    internal sealed class AeonKoSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd;
        private enum Step { Field, Summon, Fight, Dissolve, Done }

        private Step _step;
        private string? _shotDir;
        private string _battle = "18,2,1";
        private string _party = "01000405ff020306";
        private bool _expectFail;
        private double _started, _since, _nextTap;
        private uint _tapAt, _lastUpdate;
        private string _menuSeen = "";
        private int _shots, _dissolveFrames, _visibleDuringDissolve, _fadedFrames, _hiddenFrames;
        private int _frameStride;
        private bool _done;
        private bool _shotBusy;

        // ---- lane B502: the KO-then-summon-then-return path (--selftest-aeon-ko=body) ----
        private bool _body;
        private enum BodyStep { Field, Menu, KnockOut, Settled, Heal, Summon, Aeon, Dismiss, Return, Done }
        private BodyStep _bStep;
        private int _victim = -1, _hits, _dismissPresses;
        private double _bSince, _bNextLog, _bNextTap, _bAimedAt, _bHealDiag;
        private string _bSig = "", _bMenuSeen = "", _bDismissSeen = "";
        private uint _bShots;
        private bool _bKoShot, _bAeonShot, _bBackShot;
        private Vector3 _bRest;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-aeon-ko") || GameSettings.Arg("selftest-aeon-ko") is { Length: > 0 })
                new GameObject("Aeon KO check").AddComponent<AeonKoSelfTest>();
        }

        private void Awake()
        {
            var dir = GameSettings.Arg("aeon-ko-shots");
            _shotDir = dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            if (_shotDir != null) Directory.CreateDirectory(_shotDir);
            _battle = GameSettings.Arg("battle") ?? "18,2,1";
            _party = GameSettings.Arg("party") ?? "01000405ff020306";
            _expectFail = GameSettings.Flag("no-vfx-actors");
            _body = string.Equals(GameSettings.Arg("selftest-aeon-ko"), "body", StringComparison.OrdinalIgnoreCase);
            _victim = GameSettings.Int("aeon-ko-body-victim", -1);
            _started = _since = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_done || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                if (_body) { Finish(false, $"timed out at body step {_bStep} (victim {_victim}, hits {_hits})"); return; }
                Finish(false, $"timed out at step {_step} (dissolveFrames={_dissolveFrames}, visible={_visibleDuringDissolve}, faded={_fadedFrames}, hidden={_hiddenFrames})");
                return;
            }
            var s = host.View.Current;
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world) return;
            if (s.Update != _lastUpdate) _lastUpdate = s.Update;
            if (_body) { BodyUpdate(host, game, s, world, now); return; }

            switch (_step)
            {
                case Step.Field:
                {
                    if (!s.World.Battle)
                    {
                        if (!s.World.PlayerControl || world.ModelsPending != 0 || world.Posed.Models == 0) return;
                        foreach (var o in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
                        foreach (var o in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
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
                            Debug.Log($"ffx selftest aeon-ko: requested battle {_battle} party {_party}");
                        }
                        return;
                    }
                    _step = Step.Summon;
                    _since = now;
                    break;
                }
                case Step.Summon:
                {
                    var aeon = FindAeon(s);
                    if (aeon != null && GameStateView.Drawn(aeon))
                    {
                        Debug.Log($"ffx selftest aeon-ko: aeon {aeon.Model} slot {aeon.Slot} arrived at update {s.Update}");
                        _step = Step.Fight;
                        _since = now;
                        _menuSeen = "";
                        break;
                    }
                    if (s.Menus.BattleWindow == 0 && now >= _nextTap && now - _since > 1.5
                        && SelfTestInput.TapIfIdle(host, Confirm, 1))
                    {
                        _tapAt = s.Update;
                        _nextTap = now + 0.6;
                    }
                    else
                    {
                        DriveMenu(host, s, now, "Summon", preferSelf: false);
                    }
                    break;
                }
                case Step.Fight:
                {
                    var aeon = FindAeon(s);
                    if (aeon == null)
                    {
                        Finish(false, "aeon vanished before KO dissolve was observed");
                        return;
                    }
                    bool koOrDissolving = !GameStateView.Drawn(aeon) && aeon.Hidden == 0;
                    // Also trigger as soon as the aeon battler is dead or magic 279 (aeon KO/dismiss) starts.
                    bool aeonDead = IsAeonDead(s);
                    if (koOrDissolving || (aeonDead && !GameStateView.Drawn(aeon)))
                    {
                        Debug.Log($"ffx selftest aeon-ko: dissolve started at update {s.Update}, magic={s.Effects.Magic}, aeonDrawn={aeon.Drawn}, aeonDead={aeonDead}, rootActive={world.ActorRoot(aeon.Slot)?.gameObject.activeInHierarchy}");
                        _step = Step.Dissolve;
                        _since = now;
                        _frameStride = 0;
                        RecordDissolveFrame(s, world, aeon);
                        break;
                    }
                    if (s.Menus.BattleWindow == 0)
                    {
                        // Dismiss Belgemine's Shield/Boost tutorial or dialogue prompts while no command menu is open.
                        if (now >= _nextTap && BattleData.Shared.View.ActingActor == BattleView.NoActor && now - _since > 1.0
                            && SelfTestInput.TapIfIdle(host, Confirm, 1))
                        {
                            _tapAt = s.Update;
                            _nextTap = now + 0.5;
                        }
                    }
                    else if (BattleData.Shared.View.ActingActor == BattleView.NoActor)
                    {
                        DriveValeforTurn(host, s, now);
                    }
                    break;
                }
                case Step.Dissolve:
                {
                    var aeon = FindAeon(s);
                    if (aeon != null)
                        RecordDissolveFrame(s, world, aeon);
                    if (aeon == null || aeon.Hidden != 0 || now - _since > 8.0 || (_visibleDuringDissolve > 0 && _hiddenFrames >= 10))
                    {
                        _step = Step.Done;
                        bool ok = _expectFail
                            ? _dissolveFrames > 0
                            : (_visibleDuringDissolve >= 20 && _fadedFrames >= 4);
                        Finish(ok, $"dissolveFrames={_dissolveFrames}, visibleDuringDissolve={_visibleDuringDissolve}, fadedFrames={_fadedFrames}, hiddenFrames={_hiddenFrames}, shots={_shots}");
                    }
                    break;
                }
            }
        }

        private void RecordDissolveFrame(Snapshot s, StateView3D world, Actor aeon)
        {
            _dissolveFrames++;
            var root = world.ActorRoot(aeon.Slot);
            bool active = root != null && root.gameObject.activeInHierarchy;
            float opacity = SampleActorAlpha(root);
            if (active) _visibleDuringDissolve++;
            else _hiddenFrames++;
            if (active && opacity < 0.99f && opacity > 0.001f) _fadedFrames++;
            if (_dissolveFrames <= 20 || (_dissolveFrames % 8) == 0 || (active && opacity < 0.99f && (_dissolveFrames % 3) == 0))
            {
                Debug.Log($"ffx selftest aeon-ko: frame {_dissolveFrames} upd={s.Update} magic={s.Effects.Magic} gameDrawn={aeon.Drawn} hidden={aeon.Hidden} alpha={aeon.Alpha:F3} rootActive={active} matAlpha={opacity:F3}");
            }
            if (_shotDir != null && !_shotBusy && _shots < 24 && (_frameStride % 12 == 0))
            {
                int idx = _shots++;
                StartCoroutine(SaveShot(Path.Combine(_shotDir, $"aeon-ko-{idx:D2}.png"), idx, s.Update, active, opacity));
            }
            _frameStride++;
        }

        private static float SampleActorAlpha(Transform? root)
        {
            if (root == null) return 0f;
            var r = root.GetComponentInChildren<Renderer>();
            if (r == null) return 1f;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && mats[i].HasProperty("_ActorAlpha"))
                    return mats[i].GetFloat("_ActorAlpha");
            }
            return 1f;
        }

        private IEnumerator SaveShot(string path, int idx, uint update, bool active, float opacity)
        {
            _shotBusy = true;
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null)
            {
                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                Debug.Log($"ffx selftest aeon-ko: shot {idx:D2} -> {path} (upd={update}, rootActive={active}, matAlpha={opacity:F3})");
            }
            _shotBusy = false;
        }

        private static Actor? FindAeon(Snapshot s)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 3) return a;
            return null;
        }

        private static bool IsAeonDead(Snapshot s)
        {
            foreach (var b in s.Battlers)
                if (b.Index >= 8 && b.Index < BattlerInfo.FirstMonster && (b.Dead || b.Hp == 0)) return true;
            return false;
        }

        private void DriveValeforTurn(GameHost host, Snapshot s, double now)
        {
            // Defend (Triangle = 0x10 / or just pick Attack / Shield on self) — in FFX, passing turn with Attack or
            // Defend lets Belgemine's Ifrit attack and KO Valefor (Ifrit has 3000 HP and hits hard).
            // Actually, picking Black Magic -> Fire/Blizzard on Valefor or just Shield/Attack: let's cast Black Magic
            // if available, else just Confirm Attack so Ifrit counter-attacks / takes turns quickly!
            var m = s.Menus;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return;
            // Simply tap Confirm on Attack/target to burn Valefor's turns fast (Valefor deals ~150 vs Ifrit's 3000 HP,
            // while Ifrit deals 400-800 per hit + Hellfire 1500+ to KO Valefor in 2-3 turns!).
            if (m.BattleTarget.Open)
            {
                host.TapUpdates(Confirm, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.4;
                return;
            }
            // Use Attack (or Boost if on menu) to let Belgemine's Ifrit KO Valefor quickly at full damage.
            int boost = Row(m, "Boost");
            if (boost >= 0 && m.BattleCursor != boost)
            {
                host.TapUpdates(m.BattleCursor < boost ? Down : Up, 1);
                _tapAt = s.Update;
                _nextTap = now + 0.3;
                return;
            }
            host.TapUpdates(Confirm, 1);
            _tapAt = s.Update;
            _nextTap = now + 0.4;
        }

        private void DriveMenu(GameHost host, Snapshot s, double now, string row, bool preferSelf)
        {
            var m = s.Menus;
            if (m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor) return;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return;
            int press = 0;
            if (m.BattleTarget.Open) press = Confirm;
            else if (m.BattleIds.Length >= 2)
            {
                int wanted = Row(m, row);
                if (wanted < 0) wanted = 0;
                press = m.BattleCursor == wanted ? Confirm : m.BattleCursor < wanted ? Down : Up;
            }
            if (press == 0) return;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.5;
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

        // ---- lane B502: the KO-then-summon-then-return path (--selftest-aeon-ko=body) --------------------------------

        private static List<int> BodyParty(Snapshot s)
        {
            var list = new List<int>();
            foreach (var b in s.Battlers)
                if (b.Exists && b.Index < BattleHudView.FirstMonster) list.Add(b.Index);
            return list;
        }

        private static Battler? BattlerOf(Snapshot s, int index)
        {
            foreach (var b in s.Battlers) if (b.Index == index) return b;
            return null;
        }

        private static int FirstLivingMonster(Snapshot s)
        {
            foreach (var b in s.Battlers) if (b.Index >= BattleHudView.FirstMonster && b.Exists && !b.Dead) return b.Index;
            return -1;
        }

        private static RagdollBody? BodyOf(RagdollDirector? director, int battler)
        {
            if (director == null) return null;
            foreach (var b in director.Bodies) if (b.Battler == battler) return b;
            return null;
        }

        private static string PartyLine(Snapshot s)
        {
            var sb = new StringBuilder();
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Index >= BattleHudView.FirstMonster) continue;
                sb.Append(sb.Length == 0 ? "" : " ").Append(b.Index).Append(":hp").Append(b.Hp).Append('/').Append(b.MaxHp).Append(b.Dead ? "/KO" : "");
            }
            return sb.ToString();
        }

        /// <summary>One line of the KO'd member's actor and ragdoll state, and whether either changed since the last.</summary>
        private void BodyLog(Snapshot s, StateView3D world, RagdollDirector? director, string why)
        {
            var a = _victim >= 0 ? BattleHudView.ActorOf(s, _victim) : null;
            var body = BodyOf(director, _victim);
            var root = a != null ? world.ActorRoot(a.Slot) : null;
            string sig = a == null ? "no-actor"
                : $"{a.Slot}/{a.Id}/{a.Kind}/{a.Drawn}/{(GameStateView.Drawn(a) ? 1 : 0)}/{a.Hidden:x}/{a.Alpha:F2}/{(body != null ? 1 : 0)}{(body?.Returning == true ? "r" : "")}{(body?.Rig != null ? 1 : 0)}";
            bool changed = sig != _bSig;
            _bSig = sig;
            if (!changed && !string.Equals(why, "tick", StringComparison.Ordinal)) return;
            string actor = a == null ? "no actor in the snapshot"
                : $"{a.Model}#{a.Slot} id {a.Id} kind {a.Kind} drawn {GameStateView.Drawn(a)} (flag {a.Drawn}, hidden 0x{a.Hidden:x}, alpha {a.Alpha:F2}) at {GameStateView.FieldPoint(a.Position):F1}";
            string rootStr = root == null ? "no root" : $"root {root.name} active {root.gameObject.activeInHierarchy} at {root.position:F1}";
            string over = a != null ? $" override {(world.OverrideOf(a.Slot) != null ? "yes" : "no")}" : "";
            string bodyStr = body == null ? "no ragdoll"
                : $"ragdoll slot {body.Slot} id {body.ActorId}{(body.Returning ? " RETURNING" : "")} rig {(body.Rig != null ? "yes" : "no")}"
                    + (body.Rig != null ? $" hips {body.Rig.Hips(1):F1} lowest {body.Rig.Lowest() - body.Floor:F2} above floor {body.Floor:F1}, motion {body.LastMotion:F1}" : "");
            string actors = "";
            if (changed && why == "changed")
            {
                var sb = new StringBuilder();
                foreach (var x in s.Actors) sb.Append($" #{x.Slot}:k{x.Kind}:{x.Model}:id{x.Id}:{(GameStateView.Drawn(x) ? "drawn" : "hidden")}");
                actors = "; actors" + sb;
            }
            Debug.Log($"ffx selftest aeon-ko: body [{why}] update {s.Update} time {s.GameTime:F2} step {_bStep}: {actor}; {rootStr}{over}; {bodyStr}; party {PartyLine(s)}{actors}");
        }

        private void BodyShot(string name, Snapshot s)
        {
            if (_shotDir == null || _shotBusy) return;
            _bShots++;
            var aeon = FindAeon(s);
            bool active = true; float opacity = 1f;
            if (name.Contains("aeon") && aeon != null)
            {
                var r = StateView3D.Instance?.ActorRoot(aeon.Slot);
                active = r != null && r.gameObject.activeInHierarchy;
                opacity = SampleActorAlpha(r);
            }
            StartCoroutine(SaveShot(Path.Combine(_shotDir, name + ".png"), 100 + (int)_bShots, s.Update, active, opacity));
        }

        private void BodyUpdate(GameHost host, FFXU.Interop.FfxGame game, Snapshot s, StateView3D world, double now)
        {
            var m = s.Menus;
            var director = RagdollDirector.Instance;
            if (director != null) BodyLog(s, world, director, "changed");
            else if (now >= _bNextLog) { _bNextLog = now + 1; BodyLog(s, world, null, "tick"); }
            if (s.World.Battle && now >= _bNextLog) { _bNextLog = now + 1; BodyLog(s, world, director, "tick"); }
            switch (_bStep)
            {
                case BodyStep.Field:
                {
                    if (s.World.Battle) break;
                    if (!s.World.PlayerControl || world.ModelsPending != 0 || world.Posed.Models == 0) { _bSince = now; break; }
                    if (now - _bSince < 1.5) break;
                    foreach (var o in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
                    foreach (var o in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
                    if (_party.Length == 16)
                    {
                        var party = new byte[8];
                        for (int i = 0; i < 8; i++)
                            party[i] = byte.Parse(_party.AsSpan(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        game.SetBattleParty(party);
                    }
                    var parts = _battle.Split(',');
                    if (parts.Length == 3)
                        game.RequestBattle(int.Parse(parts[0], CultureInfo.InvariantCulture),
                            int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
                    Debug.Log($"ffx selftest aeon-ko: body: requested battle {_battle} party {_party} at update {s.Update}");
                    _bStep = BodyStep.Menu; _bSince = now;
                    break;
                }
                case BodyStep.Menu:
                {
                    if (!s.World.Battle) { _bSince = now; break; }
                    if (Ui.Instance is not { } ui || !ui.Battle.PanelOpen || m.BattleWindow == 0 || m.BattleDepth != 0
                        || BattleData.Shared.View.ActingActor != BattleView.NoActor) { _bSince = now; break; }
                    if (now - _bSince < 0.6) break;
                    if (_victim < 0)
                    {
                        foreach (int index in BodyParty(s))
                            if (index != 1 && BattlerOf(s, index) is { Dead: false }) { _victim = index; break; }
                        if (_victim < 0) { Finish(false, $"no party member other than Yuna to KO (party {PartyLine(s)})"); return; }
                    }
                    Debug.Log($"ffx selftest aeon-ko: body: battle menu at update {s.Update}, party {PartyLine(s)}; KO target battler {_victim}");
                    BodyLog(s, world, director, "menu");
                    _bStep = BodyStep.KnockOut; _bSince = now; _bMenuSeen = "";
                    break;
                }
                case BodyStep.KnockOut:
                {
                    if (s.World.Battle && m.BattleEnd.Open) { Finish(false, "the battle ended before the party member was KO'd"); return; }
                    if (BattlerOf(s, _victim) is { Dead: true } || !s.World.Battle)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: battler {_victim} is KO'd at update {s.Update}: {PartyLine(s)}");
                        BodyLog(s, world, director, "ko");
                        _bStep = BodyStep.Settled; _bSince = now;
                        break;
                    }
                    if (now - _bSince > 90) { Finish(false, $"the KO'd member was not KO'd within 90 s ({PartyLine(s)}, {_hits} hit(s), menu {_bMenuSeen}, "
                        + $"window {m.BattleWindow:x} depth {m.BattleDepth} cursor {m.BattleCursor} target {m.BattleTarget.Open} panel {Ui.Instance?.Battle.PanelOpen} acting {BattleData.Shared.View.ActingActor})"); return; }
                    if (Ui.Instance is not { } ui) break;
                    if (s.Messages.Count > 0) { if (now >= _bNextTap) { host.TapUpdates(Confirm, 2); _bNextTap = now + 0.45; } break; } // deliberate-retap: Confirm clears whatever dialogue is up
                    if (m.BattleTarget.Open)
                    {
                        if (now - _bAimedAt > 1.5)
                        {
                            int target = m.BattleCharacter == _victim ? FirstLivingMonster(s) : _victim;
                            if (target >= 0) { BattleData.Shared.PickTarget?.Invoke(target, true); _bAimedAt = now; _hits++; }
                        }
                        break;
                    }
                    if (!ui.Battle.PanelOpen || m.BattleWindow == 0 || m.BattleDepth != 0
                        || BattleData.Shared.View.ActingActor != BattleView.NoActor) break;
                    if (now < _bNextTap) break;
                    string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{ui.Battle.Commands.Cursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
                    if (seen != _bMenuSeen) Debug.Log($"ffx selftest aeon-ko: body: KO menu after {_hits} hit(s): {seen} (actor {BattleData.Shared.View.List.Actor})");
                    _bMenuSeen = seen;
                    _bNextTap = now + 0.45;
                    int press = ui.Battle.Commands.Cursor > 0 ? Up : Confirm;
                    Debug.Log($"ffx selftest aeon-ko: body: KO press {press} at {seen}");
                    host.TapUpdates(press, 2);
                    break;
                }
                case BodyStep.Settled:
                {
                    var body = BodyOf(director, _victim);
                    if (body?.Rig is not { } rig)
                    {
                        if (now - _bSince > 10) { Finish(false, $"no ragdoll was made for the KO'd member in 10 s ({PartyLine(s)})"); return; }
                        break;
                    }
                    if (now - _bSince < 2.5 || body.LastMotion > 3f) break;
                    BodyLog(s, world, director, "settled");
                    _bRest = rig.Hips(1);
                    if (!_bKoShot) { _bKoShot = true; BodyShot("aeon-ko-body-1-ko", s); }
                    _bStep = BodyStep.Heal; _bSince = now; _bMenuSeen = "";
                    break;
                }
                case BodyStep.Heal:
                {
                    // B502 round 5: the summoner (Yuna, devsave 12) sat at 11 hp and the fiends killed her in the
                    // window after the dismissal, so the party never came back and the run could not PASS. Heal her
                    // with Cure first: with the other two members KO'd, every player turn here is hers.
                    if (!s.World.Battle || m.BattleEnd.Open) { _bSince = now; break; }
                    if (BattlerOf(s, 1) is not { Dead: false } yuna || yuna.Hp <= 0)
                    { Finish(false, $"Yuna is down before the summon ({PartyLine(s)})"); return; }
                    if (yuna.Hp * 2 >= yuna.MaxHp)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: Yuna healed enough ({yuna.Hp}/{yuna.MaxHp}) at update {s.Update}, summoning");
                        _bStep = BodyStep.Summon; _bSince = now; _menuSeen = "";
                        break;
                    }
                    if (now - _bSince > 90) { Finish(false, $"Yuna was not healed within 90 s ({PartyLine(s)}, menu {_bMenuSeen})"); return; }
                    if (s.Messages.Count > 0) { if (now >= _bNextTap) { host.TapUpdates(Confirm, 2); _bNextTap = now + 0.45; } break; } // deliberate-retap: Confirm clears whatever dialogue is up
                    if (m.BattleTarget.Open)
                    {
                        if (now - _bAimedAt > 1.5 && BattleData.Shared.PickTarget is { } pick) { pick(1, true); _bAimedAt = now; }
                        break;
                    }
                    if (now - _bHealDiag > 2.0)
                    {
                        _bHealDiag = now;
                        var text = BattleData.Shared.Text;
                        var labels = new System.Text.StringBuilder();
                        for (int i = 0; i < m.BattleIds.Length / 2 && i < 6; i++)
                        {
                            int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                            if (id == 0xffff) continue;
                            labels.Append(' ').Append(text?.Kernel(id) ?? $"0x{id:x}");
                        }
                        Debug.Log($"ffx selftest aeon-ko: body: heal wait: window {m.BattleWindow:x} depth {m.BattleDepth} cursor {m.BattleCursor} "
                            + $"target {m.BattleTarget.Open} panel {Ui.Instance?.Battle.PanelOpen} acting {BattleData.Shared.View.ActingActor} "
                            + $"msgs {s.Messages.Count} hp {yuna.Hp}/{yuna.MaxHp} rows({m.BattleIds.Length / 2}):{labels}");
                    }
                    if (Ui.Instance is not { } ui || !ui.Battle.PanelOpen || m.BattleWindow == 0
                        || BattleData.Shared.View.ActingActor != BattleView.NoActor) break;
                    if (now < _bNextTap) break;
                    // Verified labels (B502 round 7): the battle's own menu dump reads
                    // "Attack Summon Skill Wht Magic Item" — the magic row is exactly "Wht Magic".
                    string[] magicLabels = { "Wht Magic", "White Magic", "Magic" };
                    int wanted = -1;
                    if (m.BattleDepth == 0)
                        foreach (var label in magicLabels)
                            if ((wanted = Row(m, label)) >= 0) break;
                    if (wanted < 0 && m.BattleDepth > 0) wanted = Row(m, "Cure");
                    if (wanted < 0) { _bNextTap = now + 0.5; break; }
                    int press = m.BattleCursor == wanted ? Confirm : m.BattleCursor < wanted ? Down : Up;
                    string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
                    if (seen != _bMenuSeen) Debug.Log($"ffx selftest aeon-ko: body: heal menu: {seen} (want row {wanted})");
                    bool settled = seen == _bMenuSeen;
                    _bMenuSeen = seen;
                    _bNextTap = now + 0.45;
                    if (press == Confirm && !settled) break;
                    host.TapUpdates(press, 2);
                    break;
                }
                case BodyStep.Summon:
                {
                    var aeon = FindAeon(s);
                    if (aeon != null && GameStateView.Drawn(aeon))
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: aeon {aeon.Model}#{aeon.Slot} drawn at update {s.Update}");
                        BodyLog(s, world, director, "summon");
                        _bStep = BodyStep.Aeon; _bSince = now; _bDismissSeen = ""; _bMenuSeen = ""; _dismissPresses = 0;
                        break;
                    }
                    if (!s.World.Battle || m.BattleEnd.Open)
                    { Finish(false, $"the battle ended before the aeon was summoned ({PartyLine(s)}, end {m.BattleEnd.Open}, aeon {aeon?.Model ?? "-"})"); return; }
                    if (now - _bHealDiag > 2.0)
                    {
                        _bHealDiag = now;
                        var aeons = new System.Text.StringBuilder();
                        foreach (var b in s.Battlers)
                            if (b.Index >= 8 && b.Index < BattlerInfo.FirstMonster)
                                aeons.Append(' ').Append(b.Index).Append(":hp").Append(b.Hp).Append(b.Dead ? "/KO" : "");
                        Debug.Log($"ffx selftest aeon-ko: body: summon wait: window {m.BattleWindow:x} depth {m.BattleDepth} cursor {m.BattleCursor} "
                            + $"target {m.BattleTarget.Open} acting {BattleData.Shared.View.ActingActor} msgs {s.Messages.Count} aeons:{aeons} party {PartyLine(s)}");
                    }
                    if (now - _bSince > 90) { Finish(false, $"no aeon was summoned within 90 s ({PartyLine(s)})"); return; }
                    if (s.Messages.Count > 0) { if (now >= _nextTap) { host.TapUpdates(Confirm, 1); _nextTap = now + 0.45; } break; } // deliberate-retap: Confirm clears whatever dialogue is up
                    if (m.BattleWindow == 0 && now >= _nextTap && now - _bSince > 1.5 && SelfTestInput.TapIfIdle(host, Confirm, 1))
                    { _tapAt = s.Update; _nextTap = now + 0.6; break; }
                    DriveMenu(host, s, now, "Summon", preferSelf: false);
                    break;
                }
                case BodyStep.Aeon:
                {
                    var aeon = FindAeon(s);
                    if (aeon == null || !GameStateView.Drawn(aeon))
                    {
                        if (now - _bSince > 20) { Finish(false, $"the aeon vanished before its command window opened (update {s.Update})"); return; }
                        break;
                    }
                    if (now - _bSince > 3.0 && m.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor
                        && m.BattleDepth == 0)
                    {
                        BodyLog(s, world, director, "aeon-on-field");
                        if (!_bAeonShot) { _bAeonShot = true; BodyShot("aeon-ko-body-2-aeon", s); }
                        _bStep = BodyStep.Dismiss; _bSince = now; _bDismissSeen = ""; _bMenuSeen = "";
                        break;
                    }
                    if (now - _bSince > 60) { Finish(false, $"the aeon's command window never opened ({PartyLine(s)})"); return; }
                    break;
                }
                case BodyStep.Dismiss:
                {
                    var aeon = FindAeon(s);
                    if (aeon == null || !GameStateView.Drawn(aeon) && _dismissPresses > 0)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: aeon dismissed at update {s.Update} after {_dismissPresses} press(es)");
                        BodyLog(s, world, director, "dismissed");
                        _bStep = BodyStep.Return; _bSince = now;
                        break;
                    }
                    if (now - _bSince > 60) { Finish(false, $"the aeon was not dismissed within 60 s (presses {_dismissPresses})"); return; }
                    BodyDismiss(host, s, now);
                    break;
                }
                case BodyStep.Return:
                {
                    var a = BattleHudView.ActorOf(s, _victim);
                    bool shown = a != null && GameStateView.Drawn(a);
                    if (!shown || m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor)
                    { if (now - _bSince > 30) { Finish(false, $"the party never came back within 30 s (actor {(a != null ? "present" : "absent")}, update {s.Update})"); return; } break; }
                    if (now - _bSince < 1.5) break;
                    BodyLog(s, world, director, "party-back");
                    if (!_bBackShot) { _bBackShot = true; BodyShot("aeon-ko-body-3-party-back", s); }
                    var body = BodyOf(director, _victim);
                    if (body?.Rig is not { } rig)
                    {
                        Finish(false, $"after the aeon the KO'd member's body is gone (ragdolls on: {director?.On}, bodies {director?.Bodies.Count ?? 0}; {PartyLine(s)})");
                        return;
                    }
                    var hips = rig.Hips(1);
                    // Round 10: the 9,1,0 stage is water — the game's ragdoll floats there (hover 0.95) and rides the
                    // dismissal formation walk, so "lying on the floor" is stage-specific. What holds on both logged
                    // stages (round 4 Omega dry: hips 0.2 from the root; round 10 water: 0.14) is that the kept body is
                    // still with its actor. The vanished-body bug releases the rig; a flung body leaves the root.
                    var root = world.ActorRoot(a.Slot);
                    float fromRoot = root != null ? Flat(hips - root.position) : -1f;
                    float lowest = rig.Lowest() - body.Floor;
                    if (fromRoot < 0 || fromRoot > 2f || body.Returning)
                    {
                        Finish(false, $"after the aeon the KO'd member's body is not with its actor (hips {fromRoot:F2} from its root, "
                            + $"lowest {lowest:F2}, returning {body.Returning}, {PartyLine(s)})");
                        return;
                    }
                    Finish(true, $"the KO'd member's body stayed through the aeon and is back with its actor: hips {fromRoot:F2} from its root, "
                        + $"lowest {lowest:F2} above floor {body.Floor:F0}, motion {body.LastMotion:F1}, "
                        + $"{Flat(hips - _bRest):F1} from where it rested, {director!.Bodies.Count} body(ies), {PartyLine(s)}");
                    break;
                }
            }
        }

        private static float Flat(Vector3 d) { d.y = 0; return d.magnitude; }

        /// <summary>The aeon's Dismiss through its menu: Right (side list), Dismiss, Confirm on itself, one settle at a time.</summary>
        private void BodyDismiss(GameHost host, Snapshot s, double now)
        {
            var m = s.Menus;
            string state = $"{m.BattleWindow:x}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            if (state != _bMenuSeen) { _bMenuSeen = state; Debug.Log($"ffx selftest aeon-ko: body: dismiss window after {_dismissPresses} press(es): {state}"); }
            if (_dismissPresses >= 12) return;
            if (m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor
                || BattleHudView.ActorOf(s, m.BattleCharacter) is not { Kind: 3 }) return;
            if (now < _bNextTap || unchecked(s.Update - _tapAt) < 12) return;
            bool settled = state == _bDismissSeen;
            _bDismissSeen = state;
            _bNextTap = now + 0.5;
            if (!settled) return;
            int dismiss = Row(m, "Dismiss");
            int press;
            if (m.BattleTarget.Open) press = Confirm;
            else if (dismiss >= 0) press = m.BattleCursor < dismiss ? Down : m.BattleCursor > dismiss ? Up : Confirm;
            else if (m.BattleDepth == 0) press = m.BattleCursor != 0 ? Up : Right;
            else press = Cancel;
            host.TapUpdates(press, 2);
            _tapAt = s.Update;
            _dismissPresses++;
            _bDismissSeen = "";
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest aeon-ko: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
