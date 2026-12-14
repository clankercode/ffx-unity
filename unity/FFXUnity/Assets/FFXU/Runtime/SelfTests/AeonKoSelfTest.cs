#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-aeon-ko"))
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
            _started = _since = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_done || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                Finish(false, $"timed out at step {_step} (dissolveFrames={_dissolveFrames}, visible={_visibleDuringDissolve}, faded={_fadedFrames}, hidden={_hiddenFrames})");
                return;
            }
            var s = host.View.Current;
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world) return;
            if (s.Update != _lastUpdate) _lastUpdate = s.Update;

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

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest aeon-ko: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
