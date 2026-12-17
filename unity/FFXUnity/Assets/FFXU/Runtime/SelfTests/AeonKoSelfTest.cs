#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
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
    /// party battler to KO (default: the first one that is not Yuna). <c>--aeon-ko-body-two</c> (lane B519) KOs a second
    /// member that is not Yuna too, before the summon: both bodies must stay drawn and opaque through the aeon, both lie
    /// with their actors when the party is back, and the second still lies after the first is revived.
    /// </para>
    /// <para>
    /// Lane B519 (ko-body-stays) extends the body mode: from the summon until the party is back the KO'd body is drawn
    /// at full opacity on every frame (frames counted, any below 0.99 fails), a runner's kick (Yuna's run to summon),
    /// the aeon's landing and a hit while the aeon is out (its Attack, or a fiend's on it) each push the body (logged
    /// impulse and the body's push count), the body still lies where the aeon fight left it after the dismissal, and a
    /// Phoenix Down gets it up from there. <c>--aeon-ko-clip=DIR</c> records a 60 fps clip from the summon to the
    /// revive; <c>--aeon-ko-cost</c> measures the frames while the aeon is out (main-thread work minus waits, render
    /// thread, GPU, the ragdolls' own time and physics steps); <c>--aeon-ko-f7</c> switches to Classic and back while
    /// the aeon is out (the bodies go, then fall again). <c>--ragdoll-aeon=before</c> (the director's switch) runs the
    /// behaviour from before B519, for the red run and the cost baseline. Every check is logged; the run finishes all
    /// steps and fails at the end if any check failed.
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
        private enum BodyStep { Field, Menu, KnockOut, Settled, Heal, Summon, Aeon, Attack, Dismiss, Return, Revive, Done }
        private BodyStep _bStep;
        private int _victim = -1, _hits, _dismissPresses;
        // lane B519: --aeon-ko-body-two, a second member KO'd before the summon (-1: none; -2: wanted, not picked yet)
        private int _second = -1;
        // lane B519: the summon gap, per victim: the update its battler left the field and whether the gap was logged
        private uint _offAt1, _offAt2, _aeonAt;
        private bool _gapLogged;
        // lane B519: Yuna healed in the middle of the KOs (two KO's take long; the fiends wore her down in run 10)
        private bool _healThenKo;
        private int _midHeals;
        private double _bSince, _bNextLog, _bNextTap, _bAimedAt, _bHealDiag;
        private string _bSig = "", _bMenuSeen = "", _bDismissSeen = "";
        private uint _bShots;
        private bool _bKoShot, _bAeonShot, _bBackShot;
        private Vector3 _bRest;

        // ---- lane B519: the body through the summon, its pushes, the revive, the clip and the cost ----
        private readonly List<string> _verdicts = new();
        private bool _failed;
        private SelfTestProgress? _progress;
        private bool _watchOpacity;
        private int _heldFrames, _bFadedFrames, _gameFadedFrames, _goneFrames;
        private string _firstFade = "";
        private float _leastOpacity = 1f;
        private int _kicks, _landings, _hitsOnAeon, _otherHits;
        private string _firstKick = "", _firstLanding = "", _firstHit = "";
        private int _landBase = -1, _hitBase = -1;
        private bool _landPushed, _hitPushed;
        private double _hitAt = -1;
        private Vector3 _hipsAtDismiss, _rootAtBack, _fallRoot;
        private uint _reviveBase;
        private double _revivedAt = -1;
        private string _bItemSeen = "";
        private readonly List<string> _shotQueue = new();
        private string? _clipDir;
        private FrameClip? _clip;
        private bool _clipOn;
        private bool _cost, _costOn;
        private ProfilerRecorder _recMain, _recWait, _recGfxWait, _recRender, _recGpu;
        private readonly List<double> _cMain = new(8192), _cRender = new(8192), _cGpu = new(8192), _cGap = new(8192);
        private bool _f7;
        private int _f7Step;
        private double _f7At;
        private const int FrameRate = 60;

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
            if (GameSettings.Flag("aeon-ko-body-two")) _second = -2;
            // lane B519: where to carry the KO'd body before the summon (X,Z on the ground: on Yuna's summon run)
            if (GameSettings.Arg("aeon-ko-body-place") is { } place && place.Split(',') is { Length: 2 } xz
                && float.TryParse(xz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float px)
                && float.TryParse(xz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float pz))
                _placeAt = new Vector2(px, pz);
            _started = _since = Time.realtimeSinceStartupAsDouble;
            if (!_body) return;
            _progress = new SelfTestProgress("aeon-ko body");
            Application.logMessageReceived += OnLog;
            var clip = GameSettings.Arg("aeon-ko-clip");
            _clipDir = clip == null ? null : Path.GetFullPath(Path.IsPathRooted(clip) ? clip : Path.Combine(Paths.Data, clip));
            _cost = GameSettings.Flag("aeon-ko-cost");
            _f7 = GameSettings.Flag("aeon-ko-f7");
            if (_clipDir != null || _cost) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = FrameRate; }
            if (_cost) StartCostRecorders();
            if (_clipDir != null) { _clip = new FrameClip(_clipDir, 60 * 150); StartCoroutine(ClipFrames()); }
            Debug.Log($"ffx selftest aeon-ko: body mode (ragdolls before B519: {RagdollDirector.BeforeKoBodyStays}, clip {_clipDir ?? "none"}, "
                + $"cost {_cost}, F7 {_f7})");
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            DisposeCostRecorders();
        }

        /// <summary>The clip's frames, each taken at the end of its frame (as drawn), from the summon to the revive.</summary>
        private IEnumerator ClipFrames()
        {
            var end = new WaitForEndOfFrame();
            while (!_done)
            {
                yield return end;
                if (_clipOn && _clip != null && GameHost.Instance?.View.Current is { } cs) _clip.Frame(cs.Update);
            }
        }

        private void LateUpdate()
        {
            if (_done || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", _body ? 420 : 180))
            {
                if (_body) { Finish(false, $"timed out at body step {_bStep} (victim {_victim}, hits {_hits})"); return; }
                Finish(false, $"timed out at step {_step} (dissolveFrames={_dissolveFrames}, visible={_visibleDuringDissolve}, faded={_fadedFrames}, hidden={_hiddenFrames})");
                return;
            }
            var s = host.View.Current;
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world) return;
            if (s.Update != _lastUpdate) _lastUpdate = s.Update;
            if (_body)
            {
                if ((_clipDir != null || _cost) && Application.targetFrameRate != FrameRate) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = FrameRate; }
                BodyUpdate(host, game, s, world, now);
                if (_done) return;
                BodyWatch(s, world, now);
                if (_progress != null && _progress.Check(now, _bStep.ToString(), s.Update,
                        _bStep == BodyStep.Field ? SelfTestProgress.BootStallSeconds : 15, $"the game to move on at body step {_bStep}"))
                    Finish(false, _progress.Message);
                return;
            }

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
            // lane B519: a still asked for while another was being taken is taken next (a frame or two later)
            if (_shotQueue.Count > 0 && GameHost.Instance?.View.Current is { } next)
            {
                string name = _shotQueue[0];
                _shotQueue.RemoveAt(0);
                BodyShot(name, next);
            }
        }

        /// <summary>
        /// Lane B519: logs, once per battle, how many updates before the aeon first showed (its battler on the field or
        /// its actor listed) each KO'd victim's battler left the field; the body hold must not depend on that gap.
        /// </summary>
        private void SummonGap(Snapshot s)
        {
            if (_gapLogged) return;
            Track(s, _victim, ref _offAt1);
            if (_second >= 0) Track(s, _second, ref _offAt2);
            bool aeon = FindAeon(s) != null;
            if (!aeon)
                foreach (var b in s.Battlers)
                    if (b.Index >= 8 && b.Index < 20 && b.Exists) { aeon = true; break; }
            if (!aeon || _aeonAt != 0) return;
            _aeonAt = s.Update;
            _gapLogged = true;
            Debug.Log($"ffx selftest aeon-ko: body: summon gap: the aeon first showed at update {_aeonAt}; "
                + $"{GapText(_victim, _offAt1)}{(_second >= 0 ? "; " + GapText(_second, _offAt2) : "")}");
        }

        private static void Track(Snapshot s, int index, ref uint offAt)
        {
            if (index < 0 || BattlerOf(s, index) is not { } b) return;
            if (b.Exists) offAt = 0;
            else if (offAt == 0) offAt = s.Update;
        }

        private string GapText(int index, uint offAt) => offAt == 0
            ? $"battler {index} still on the field"
            : $"battler {index} left the field {_aeonAt - offAt} update(s) before (at update {offAt})";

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
            if (_shotDir == null) return;
            if (_shotBusy) { _shotQueue.Add(name); return; }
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
            if (s.World.Battle) SummonGap(s);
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
                    if (_second == -2)
                    {
                        foreach (int index in BodyParty(s))
                            if (index != 1 && index != _victim && BattlerOf(s, index) is { Dead: false }) { _second = index; break; }
                        if (_second < 0) { Finish(false, $"no second party member other than Yuna to KO (party {PartyLine(s)})"); return; }
                    }
                    Debug.Log($"ffx selftest aeon-ko: body: battle menu at update {s.Update}, party {PartyLine(s)}; KO target battler {_victim}{(_second >= 0 ? $", then battler {_second}" : "")}");
                    BodyLog(s, world, director, "menu");
                    _bStep = BodyStep.KnockOut; _bSince = now; _bMenuSeen = "";
                    break;
                }
                case BodyStep.KnockOut:
                {
                    if (s.World.Battle && m.BattleEnd.Open) { Finish(false, "the battle ended before the party member was KO'd"); return; }
                    int want = KoTarget(s);
                    if (want < 0 || !s.World.Battle)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: battler {_victim}{(_second >= 0 ? $" and battler {_second}" : "")} KO'd at update {s.Update}: {PartyLine(s)}");
                        BodyLog(s, world, director, "ko");
                        _bStep = BodyStep.Settled; _bSince = now;
                        break;
                    }
                    if (now - _bSince > (_second >= 0 ? 180 : 90)) { Finish(false, $"the KO'd member(s) were not KO'd within {(_second >= 0 ? 180 : 90)} s ({PartyLine(s)}, {_hits} hit(s), menu {_bMenuSeen}, "
                        + $"window {m.BattleWindow:x} depth {m.BattleDepth} cursor {m.BattleCursor} target {m.BattleTarget.Open} panel {Ui.Instance?.Battle.PanelOpen} acting {BattleData.Shared.View.ActingActor})"); return; }
                    if (Ui.Instance is not { } ui) break;
                    if (s.Messages.Count > 0) { if (now >= _bNextTap) { host.TapUpdates(Confirm, 2); _bNextTap = now + 0.45; } break; } // deliberate-retap: Confirm clears whatever dialogue is up
                    if (m.BattleTarget.Open)
                    {
                        if (now - _bAimedAt > 1.5)
                        {
                            int target = m.BattleCharacter == want ? FirstLivingMonster(s) : want;
                            if (target >= 0) { BattleData.Shared.PickTarget?.Invoke(target, true); _bAimedAt = now; _hits++; }
                        }
                        break;
                    }
                    if (!ui.Battle.PanelOpen || m.BattleWindow == 0 || m.BattleDepth != 0
                        || BattleData.Shared.View.ActingActor != BattleView.NoActor) break;
                    if (now < _bNextTap) break;
                    if (m.BattleCharacter == 1 && BattlerOf(s, 1) is { Dead: false } low && low.Hp * 5 < low.MaxHp * 3 && _midHeals < 6)
                    {
                        // Yuna's own turn with her under 60%: she cures herself first, then the KOs go on
                        _midHeals++;
                        Debug.Log($"ffx selftest aeon-ko: body: Yuna at {low.Hp}/{low.MaxHp} on her turn during the KOs: Cure first (heal {_midHeals})");
                        _healThenKo = true;
                        _bStep = BodyStep.Heal; _bSince = now; _bMenuSeen = "";
                        break;
                    }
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
                    if (_second >= 0 && BodyOf(director, _second)?.Rig == null)
                    {
                        if (now - _bSince > 10) { Finish(false, $"no ragdoll was made for the second KO'd member (battler {_second}) in 10 s ({PartyLine(s)})"); return; }
                        break;
                    }
                    if (_placeAt is { } placeAt && !_placed)
                    {
                        // lane B519: no stage's formation puts a KO'd body on Yuna's summon run (each falls at its own slot,
                        // beside her line), so the body is carried there lying, as it lay, and left to settle again
                        _placed = true;
                        var from = rig.Hips(1);
                        var shift = new Vector3(placeAt.x - from.x, 0f, placeAt.y - from.z);
                        Carry(body, rig, shift);
                        Debug.Log($"ffx selftest aeon-ko: body: carried the body {Flat(shift):F1} from {Flat3(from)} to {Flat3(from + shift)} (--aeon-ko-body-place)");
                        _bSince = now;
                        break;
                    }
                    BodyLog(s, world, director, "settled");
                    _bRest = rig.Hips(1);
                    _fallRoot = world.ActorRoot(body.Slot) is { } fellAt ? fellAt.position : _bRest;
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
                    if (_healThenKo && yuna.Hp * 5 >= yuna.MaxHp * 3)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: Yuna healed ({yuna.Hp}/{yuna.MaxHp}) at update {s.Update}, back to the KOs");
                        _healThenKo = false;
                        _bStep = BodyStep.KnockOut; _bSince = now; _bMenuSeen = "";
                        break;
                    }
                    if (!_healThenKo && yuna.Hp * 2 >= yuna.MaxHp)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: Yuna healed enough ({yuna.Hp}/{yuna.MaxHp}) at update {s.Update}, summoning");
                        _bStep = BodyStep.Summon; _bSince = now; _menuSeen = "";
                        // lane B519: from here to the revive every frame of a lying body is counted, and the clip runs
                        _watchOpacity = true;
                        _clipOn = _clip != null;
                        BodyShot("aeon-ko-body-2-summon", s);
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
                    if (_healThenKo && m.BattleDepth == 0 && m.BattleCharacter != 1)
                    {
                        // another member's turn came first (Yuna's Cure is cast; the KO step acts for it and cures again on her next low turn)
                        _healThenKo = false;
                        _bStep = BodyStep.KnockOut; _bSince = now; _bMenuSeen = "";
                        break;
                    }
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
                        BodyShot("aeon-ko-body-3-aeon-arrives", s);
                        if (_cost) StartCost(director);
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
                        if (!_bAeonShot) { _bAeonShot = true; BodyShot("aeon-ko-body-4-aeon-landed", s); }
                        Verdict(_landings > 0 && _landPushed, $"the aeon's landing pushed the body ({_landings} landing impulse(s): {Or(_firstLanding)})");
                        _bStep = BodyStep.Attack; _bSince = now; _bDismissSeen = ""; _bMenuSeen = ""; _menuSeen = "";
                        break;
                    }
                    if (now - _bSince > 60) { Finish(false, $"the aeon's command window never opened ({PartyLine(s)})"); return; }
                    break;
                }
                case BodyStep.Attack:
                {
                    // lane B519: the aeon attacks, turn after turn, until a hit while it is out pushed a body (its own hits
                    // splash the bodies near the fiend it hits; the fiends' hits on it, where the party stood, splash the bodies)
                    var aeon = FindAeon(s);
                    if (aeon == null || !GameStateView.Drawn(aeon) || IsAeonDead(s))
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: the aeon is gone during its fight at update {s.Update} (KO'd: {IsAeonDead(s)}); the party comes back");
                        Verdict(_hitPushed, $"a hit while the aeon was out pushed the body ({_hitsOnAeon} on the aeon, {_otherHits} other: {Or(_firstHit)})");
                        BodyLog(s, world, director, "aeon-gone");
                        _hipsAtDismiss = LyingHips(director);
                        StopCost(director);
                        _bStep = BodyStep.Return; _bSince = now;
                        break;
                    }
                    if (!s.World.Battle || m.BattleEnd.Open) { Finish(false, $"the battle ended while the aeon was out ({PartyLine(s)})"); return; }
                    if (_f7 && F7Step(s, director, now)) break;
                    bool hitSeen = _hitPushed && _hitAt >= 0 && now - _hitAt > 2.0;
                    if ((hitSeen || now - _bSince > 75) && (!_f7 || _f7Step >= 3) && m.BattleWindow != 0 && m.BattleDepth == 0
                        && BattleData.Shared.View.ActingActor == BattleView.NoActor && BattleHudView.ActorOf(s, m.BattleCharacter) is { Kind: 3 })
                    {
                        Verdict(_hitPushed, $"a hit while the aeon was out pushed the body ({_hitsOnAeon} on the aeon, {_otherHits} other: {Or(_firstHit)})");
                        BodyShot("aeon-ko-body-5-after-hits", s);
                        _bStep = BodyStep.Dismiss; _bSince = now; _bDismissSeen = ""; _bMenuSeen = "";
                        break;
                    }
                    if (hitSeen) break;
                    if (s.Messages.Count > 0) { if (now >= _nextTap && SelfTestInput.TapIfIdle(host, Confirm, 1)) _nextTap = now + 0.45; break; }
                    if (BattleHudView.ActorOf(s, m.BattleCharacter) is not { Kind: 3 }) break;
                    DriveMenu(host, s, now, "Attack", preferSelf: false);
                    break;
                }
                case BodyStep.Dismiss:
                {
                    var aeon = FindAeon(s);
                    if (aeon == null || !GameStateView.Drawn(aeon) && _dismissPresses > 0)
                    {
                        Debug.Log($"ffx selftest aeon-ko: body: aeon dismissed at update {s.Update} after {_dismissPresses} press(es)");
                        BodyLog(s, world, director, "dismissed");
                        _hipsAtDismiss = LyingHips(director);
                        StopCost(director);
                        BodyShot("aeon-ko-body-6-dismissed", s);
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
                    if (!_bBackShot) { _bBackShot = true; BodyShot("aeon-ko-body-7-party-back", s); }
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
                    Verdict(true, $"the KO'd member's body stayed through the aeon and is back with its actor: hips {fromRoot:F2} from its root, "
                        + $"lowest {lowest:F2} above floor {body.Floor:F0}, motion {body.LastMotion:F1}, "
                        + $"{Flat(hips - _bRest):F1} from where it rested, {director!.Bodies.Count} body(ies), {PartyLine(s)}");
                    // lane B519: where the aeon fight left it, not snapped back to where it fell
                    float sinceDismiss = Flat(hips - _hipsAtDismiss);
                    Verdict(sinceDismiss <= 20f, $"the body still lies where the aeon fight left it: {sinceDismiss:F1} from its place at the dismissal "
                        + $"(that place {Flat(_hipsAtDismiss - _bRest):F1} from where it first rested; the fall's root {Flat(hips - _fallRoot):F1} away now)");
                    if (_second >= 0) SecondWithItsActor(s, world, director, "after the aeon");
                    _rootAtBack = root != null ? root.position : hips;
                    _reviveBase = director.LastReviveUpdate;
                    _bStep = BodyStep.Revive; _bSince = now; _bItemSeen = ""; _bMenuSeen = "";
                    break;
                }
                case BodyStep.Revive:
                {
                    var body = BodyOf(director, _victim);
                    if (_revivedAt < 0 && director != null && director.LastReviveUpdate != _reviveBase && body is { Returning: true })
                    {
                        _revivedAt = now;
                        float off = Flat(body.LiePoint - _lastHips);
                        Verdict(off <= 4f, $"the revive gets up from where the body lay: gets up at {body.LiePoint:F1}, {off:F1} from its hips as it lay "
                            + $"({Flat(body.LiePoint - _fallRoot):F1} from where it fell, {Flat(body.LiePoint - _rootAtBack):F1} from its root at the party's return)");
                        BodyShot("aeon-ko-body-8-revived", s);
                        _watchOpacity = false;
                        break;
                    }
                    if (_revivedAt >= 0)
                    {
                        if (now - _revivedAt < 4.0) break;
                        BodyShot("aeon-ko-body-9-up", s);
                        if (_second >= 0) SecondWithItsActor(s, world, director, "after the first's revive");
                        _clipOn = false;
                        _bStep = BodyStep.Done;
                        StartCoroutine(FinishBody());
                        return;
                    }
                    if (!s.World.Battle || m.BattleEnd.Open) { Finish(false, $"the battle ended before the revive ({PartyLine(s)})"); return; }
                    if (now - _bSince > 90) { Finish(false, $"no revive within 90 s ({PartyLine(s)}, menu {_bItemSeen})"); return; }
                    DriveRevive(host, s, now);
                    break;
                }
            }
        }

        // ---- lane B519 -----------------------------------------------------------------------------------------------

        private Vector3 _lastHips;
        // each runner's nearest pass to the lying body's hips (ground distance, game units) at a run speed, by model
        private readonly Dictionary<int, (Vector3 at, double time, uint update)> _runnerWas = new Dictionary<int, (Vector3, double, uint)>();
        private readonly Dictionary<string, float> _nearestPass = new Dictionary<string, float>();
        private float _bodyReach;
        private bool _aeonOut;

        private void Verdict(bool ok, string what)
        {
            _verdicts.Add($"{(ok ? "ok" : "FAILED")}: {what}");
            Debug.Log($"ffx selftest aeon-ko: check {(ok ? "ok" : "FAILED")}: {what}");
            if (!ok) _failed = true;
        }

        private static string Or(string s) => s.Length == 0 ? "none" : s;

        /// <summary>Lane B519 (<c>--aeon-ko-body-two</c>): who the KO step aims at next (the first, then the second; -1: all down).</summary>
        private int KoTarget(Snapshot s)
        {
            if (BattlerOf(s, _victim) is not { Dead: true }) return _victim;
            if (_second >= 0 && BattlerOf(s, _second) is not { Dead: true }) return _second;
            return -1;
        }

        /// <summary>Lane B519 (<c>--aeon-ko-body-two</c>): the second KO'd member's body still lies, held, with its actor.</summary>
        private void SecondWithItsActor(Snapshot s, StateView3D world, RagdollDirector? director, string when)
        {
            var body = BodyOf(director, _second);
            var a = BattleHudView.ActorOf(s, _second);
            var root = a != null ? world.ActorRoot(a.Slot) : null;
            if (body?.Rig is not { } rig || a == null || root == null)
            {
                Verdict(false, $"{when} the second KO'd member's body (battler {_second}) is gone (body {(body?.Rig != null ? "lying" : "none")}, actor {(a != null ? "present" : "absent")})");
                return;
            }
            float fromRoot = Flat(rig.Hips(1) - root.position);
            Verdict(fromRoot <= 2f && !body.Returning && body.Held && root.gameObject.activeInHierarchy,
                $"{when} the second KO'd member's body (battler {_second}) still lies, held, with its actor: hips {fromRoot:F2} from its root, "
                + $"held {body.Held}, root shown {root.gameObject.activeInHierarchy}, returning {body.Returning}");
        }

        private Vector3 LyingHips(RagdollDirector? director) => BodyOf(director, _victim)?.Rig is { } rig ? rig.Hips(1) : _lastHips;

        private static int PushesOfAll()
        {
            int n = 0;
            if (RagdollDirector.Instance is { } d) foreach (var b in d.Bodies) n += b.Pushes;
            return n;
        }

        /// <summary>The director's own lines say what pushed a body: a run, the aeon's landing, a hit (and on whom).</summary>
        private void OnLog(string message, string stack, LogType type)
        {
            if (_done || message == null || !message.StartsWith("ffx ragdolls: ", StringComparison.Ordinal)) return;
            bool push = message.StartsWith("ffx ragdolls: push from ", StringComparison.Ordinal);
            bool wave = message.StartsWith("ffx ragdolls: a wave from ", StringComparison.Ordinal);
            if (!push && !wave) return;
            string line = message.Length > 220 ? message.Substring(0, 220) : message;
            if (message.Contains("(a run by "))
            {
                _kicks++;
                if (_firstKick.Length == 0) _firstKick = line;
                return;
            }
            if (message.Contains(" lands (its body "))
            {
                _landings++;
                if (_firstLanding.Length == 0) _firstLanding = line;
                if (push) _landPushed = true; else if (_landBase < 0) _landBase = PushesOfAll();
                return;
            }
            int at = message.IndexOf(" on battler ", StringComparison.Ordinal);
            if (!_aeonOut || at < 0 || !message.Contains(" hit of ")) return;
            int end = at + 12;
            while (end < message.Length && char.IsDigit(message[end])) end++;
            int battler = int.TryParse(message.Substring(at + 12, end - at - 12), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? b : -1;
            if (battler >= AeonPreviewPane.FirstAeon && battler < BattlerInfo.FirstMonster) _hitsOnAeon++; else _otherHits++;
            if (_firstHit.Length == 0) _firstHit = line;
            if (push) { _hitPushed = true; _hitAt = Time.realtimeSinceStartupAsDouble; }
            else if (_hitBase < 0) _hitBase = PushesOfAll();
        }

        /// <summary>
        /// Each frame of the body mode: whether the aeon is out, every lying body's drawing while watched (its root shown
        /// and at full opacity; the game's own alpha and hiding of the fighter are counted beside it), the pushes a wave
        /// gives later than its line, and the cost frames.
        /// </summary>
        private void BodyWatch(Snapshot s, StateView3D world, double now)
        {
            var aeon = FindAeon(s);
            _aeonOut = aeon != null && GameStateView.Drawn(aeon);
            var director = RagdollDirector.Instance;
            if (BodyOf(director, _victim) is { Rig: { } lying } victimBody) { _lastHips = lying.Hips(1); _bodyReach = lying.Size * .6f; NearestPasses(s, victimBody.Slot); }
            if (_landBase >= 0 && !_landPushed && PushesOfAll() > _landBase) _landPushed = true;
            if (_hitBase >= 0 && !_hitPushed && PushesOfAll() > _hitBase) { _hitPushed = true; _hitAt = now; }
            if (_costOn) SampleCost();
            if (!_watchOpacity || director == null) return;
            foreach (var body in director.Bodies)
            {
                if (body.Rig == null || body.Returning) continue;
                var a = BattleHudView.ActorOf(s, body.Battler);
                if (a == null || a.Slot != body.Slot) continue;
                var root = world.ActorRoot(a.Slot);
                bool active = root != null && root.gameObject.activeInHierarchy;
                float alpha = active ? SampleActorAlpha(root) : 0f;
                _heldFrames++;
                if (a.Alpha < 0.99f || a.Hidden != 0 || !GameStateView.Drawn(a)) _gameFadedFrames++;
                if (!active) _goneFrames++;
                else if (alpha < 0.99f) _bFadedFrames++;
                if (alpha < _leastOpacity) _leastOpacity = alpha;
                if ((!active || alpha < 0.99f) && _firstFade.Length == 0)
                    _firstFade = $"{body.Model.Name}#{body.Slot} at update {s.Update} (step {_bStep}): root shown {active}, opacity {alpha:F3}, "
                        + $"game alpha {a.Alpha:F2}, hidden 0x{a.Hidden:x}, drawn {GameStateView.Drawn(a)}";
            }
        }

        /// <summary>
        /// How near each party member's path came to the lying body this update at a run speed (as the director's kick
        /// reads it: its place last update and this, on the ground), kept per model for the report.
        /// </summary>
        private void NearestPasses(Snapshot s, ushort lyingSlot)
        {
            foreach (var a in s.Actors)
            {
                if (a.Kind != 0 || a.Slot == lyingSlot) continue;
                var to = GameStateView.FieldPoint(a.Position);
                bool had = _runnerWas.TryGetValue(a.Slot, out var was);
                _runnerWas[a.Slot] = (to, s.GameTime, s.Update);
                string key = $"{a.Model}#{a.Slot}";
                bool running = false;
                float speed = 0f, d = float.MaxValue;
                if (had && s.Update == was.update + 1 && s.GameTime > was.time && GameStateView.Drawn(a))
                {
                    var from = was.at;
                    speed = new Vector2(to.x - from.x, to.z - from.z).magnitude / (float)(s.GameTime - was.time);
                    running = speed >= RagdollDirector.RunningSpeed && speed <= RagdollDirector.WarpSpeed;
                    if (running)
                    {
                        var ab = new Vector2(to.x - from.x, to.z - from.z);
                        var ap = new Vector2(_lastHips.x - from.x, _lastHips.z - from.z);
                        float u = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
                        d = (ap - ab * u).magnitude;
                    }
                }
                // the run's path in the log (where it starts, its nearest pass, where it ends), to place a body on it
                bool wasRunning = _runningNow.Contains(a.Slot);
                if (running && !wasRunning)
                {
                    _runningNow.Add(a.Slot);
                    Debug.Log($"ffx selftest aeon-ko: body: {key} runs from {Flat3(was.at)} at update {s.Update} ({speed:F0} units/s); body hips {Flat3(_lastHips)}");
                }
                else if (!running && wasRunning)
                {
                    _runningNow.Remove(a.Slot);
                    Debug.Log($"ffx selftest aeon-ko: body: {key} stops running at {Flat3(to)} at update {s.Update}");
                }
                if (!running) continue;
                if (!_nearestPass.TryGetValue(key, out float best) || d < best)
                {
                    _nearestPass[key] = d;
                    Debug.Log($"ffx selftest aeon-ko: body: {key} nearest pass {d:F1} at {Flat3(to)} (update {s.Update})");
                }
            }
        }

        private readonly HashSet<int> _runningNow = new HashSet<int>();
        private Vector2? _placeAt;
        private bool _placed;

        /// <summary>
        /// <c>--aeon-ko-body-place</c>: moves a lying body by <paramref name="shift"/> as it lies (every body's place in
        /// PhysX, its transform and both drawn places), still, woken where it is drawn first; under water its float
        /// anchor follows.
        /// </summary>
        private static void Carry(RagdollBody body, RagdollRig rig, Vector3 shift)
        {
            rig.Rouse();
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                ref var part = ref rig.Parts[b];
                part.Body.position += shift;
                part.Body.linearVelocity = Vector3.zero;
                part.Body.angularVelocity = Vector3.zero;
                part.At.position += shift;
                part.Was += shift;
                part.Now += shift;
                part.Body.WakeUp();
            }
            body.Anchored = false;
            body.Settled = false;
        }

        private static string Flat3(Vector3 v) =>
            $"({v.x.ToString("F1", CultureInfo.InvariantCulture)}, {v.z.ToString("F1", CultureInfo.InvariantCulture)})";

        private string NearestPassText()
        {
            if (_nearestPass.Count == 0) return "no party member ran while the body lay";
            var sb = new StringBuilder();
            foreach (var kv in _nearestPass) sb.Append(sb.Length > 0 ? ", " : "").Append(kv.Key).Append(' ').Append(kv.Value.ToString("F1", CultureInfo.InvariantCulture));
            return $"nearest run passes {sb} units (kick reach {_bodyReach.ToString("F1", CultureInfo.InvariantCulture)})";
        }

        /// <summary>
        /// <c>--aeon-ko-f7</c>: Classic while the aeon is out (the bodies go: Classic draws the game's own), then
        /// Remastered again (the KO'd fall anew, kept in view). True while it holds the step.
        /// </summary>
        private bool F7Step(Snapshot s, RagdollDirector? director, double now)
        {
            if (!_landPushed && _f7Step == 0) return false;
            switch (_f7Step)
            {
                case 0:
                    if (!LiveLook.Set(true, "aeon-ko self-test")) { Verdict(false, "F7: the look is pinned (--look=); can't switch"); _f7Step = 3; return false; }
                    _f7Step = 1; _f7At = now;
                    return true;
                case 1:
                    if (now - _f7At < 2.0) return true;
                    Verdict(director == null || director.Bodies.Count == 0, $"F7 to Classic mid-aeon: the bodies go ({director?.Bodies.Count ?? 0} left)");
                    BodyShot("aeon-ko-body-f7-classic", s);
                    LiveLook.Set(false, "aeon-ko self-test");
                    _f7Step = 2; _f7At = now;
                    return true;
                case 2:
                    if (BodyOf(director, _victim)?.Rig != null && now - _f7At > 2.0)
                    {
                        Verdict(true, $"F7 back to Remastered: the KO'd fall again ({director!.Bodies.Count} body(ies)) and stay in view");
                        BodyShot("aeon-ko-body-f7-back", s);
                        _f7Step = 3;
                        return false;
                    }
                    if (now - _f7At > 10) { Verdict(false, "F7 back to Remastered: no body within 10 s"); _f7Step = 3; return false; }
                    return true;
            }
            return false;
        }

        /// <summary>The standing member's Item › Phoenix Down on the KO'd member, one settled press at a time.</summary>
        private void DriveRevive(GameHost host, Snapshot s, double now)
        {
            var m = s.Menus;
            var data = BattleData.Shared;
            var list = data.View.List;
            var text = data.Text;
            if (text == null || Ui.Instance is not { } ui) return;
            if (s.Messages.Count > 0) { if (now >= _bNextTap && SelfTestInput.TapIfIdle(host, Confirm, 2)) _bNextTap = now + 0.45; return; }
            if (m.BattleTarget.Open)
            {
                if (now - _bAimedAt > 1.5 && data.PickTarget is { } pick) { pick(_victim, true); _bAimedAt = now; }
                return;
            }
            if (!ui.Battle.PanelOpen || m.BattleWindow == 0 || data.View.ActingActor != BattleView.NoActor || !list.Open) return;
            if (now < _bNextTap || unchecked(s.Update - _tapAt) < 10) return;
            string seen = $"{list.Actor}/{list.Depth}/{list.Cursor}/{list.Count}";
            bool settled = seen == _bItemSeen;
            _bItemSeen = seen;
            _bNextTap = now + 0.35;
            if (!settled) return;
            string want = list.Depth >= 1 ? "Phoenix Down" : "Item";
            int cell = -1;
            for (int i = 0; i < list.Count && cell < 0; i++)
                if (!list.Cells[i].Blank && !list.Cells[i].Locked && text.Kernel(list.Cells[i].Id) == want) cell = i;
            int press;
            if (cell < 0) press = list.Depth >= 1 ? Cancel : 0;
            else press = list.Cursor != cell ? CommandList.Step(list.Cursor, cell, list.Columns, list.Count) : Confirm;
            if (press == 0) { Debug.Log($"ffx selftest aeon-ko: body: no {want} for actor {list.Actor} at depth {list.Depth}"); return; }
            host.TapUpdates(press, 2);
            _tapAt = s.Update;
            _bItemSeen = "";
        }

        private IEnumerator FinishBody()
        {
            Verdict(_heldFrames > 0 && _goneFrames == 0 && _bFadedFrames == 0,
                $"the lying body was drawn at full opacity on every frame from the summon to the revive: {_heldFrames} frame(s), {_goneFrames} hidden, "
                + $"{_bFadedFrames} faded (least {_leastOpacity:F3}; first {Or(_firstFade)}); the game hid or faded the fighter on {_gameFadedFrames} of them");
            Verdict(_kicks > 0, $"a runner kicked the body ({_kicks} kick(s): {Or(_firstKick)}; {NearestPassText()})");
            if (_clip != null)
            {
                _clip.Close();
                double wait = Time.realtimeSinceStartupAsDouble + 10;
                while (_clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < wait) yield return null;
                Debug.Log($"ffx selftest aeon-ko: clip: {_clip.Frames} frames ({_clip.Skipped} skipped, {_clip.Refused} refused) at {FrameRate} fps in {_clipDir}");
            }
            while (_shotBusy) yield return null;
            Finish(!_failed, $"{_verdicts.Count} check(s), {(_failed ? "some FAILED" : "all ok")}: " + string.Join("; ", _verdicts));
        }

        // ---- lane B519: the cost while the aeon is out --------------------------------------------------------------

        private void StartCost(RagdollDirector? director)
        {
            if (!_cost || _costOn) return;
            _costOn = true;
            if (director != null) { director.Measure = true; director.TakeCost(); }
        }

        private void StopCost(RagdollDirector? director)
        {
            if (!_costOn) return;
            _costOn = false;
            string own = "n/a";
            if (director != null)
            {
                var (ms, most, frames, _, _) = director.TakeCost(out var split);
                own = FormattableString.Invariant($"{ms:F3} ms a frame (most {most:F3}) over {frames} frame(s), Simulate {split.StepMs:F3}, follow {split.FollowMs:F3}, physics steps {split.Steps}");
            }
            Debug.Log($"ffx selftest aeon-ko: cost while the aeon is out ({(RagdollDirector.BeforeKoBodyStays ? "before B519" : "B519")}, {_cGap.Count} frames): "
                + $"mainWork {CostStat(_cMain)}, render {CostStat(_cRender)}, gpu {CostStat(_cGpu)}, gap {CostStat(_cGap)}; ragdolls {own}");
        }

        private void StartCostRecorders()
        {
            _recMain = TryRecorder("CPU Main Thread Frame Time");
            _recWait = TryRecorder("CPU Main Thread Present Wait Time");
            _recGfxWait = TryRecorder("Gfx.WaitForPresentOnGfxThread");
            _recRender = TryRecorder("CPU Render Thread Frame Time");
            _recGpu = TryRecorder("GPU Frame Time");
        }

        private void DisposeCostRecorders()
        {
            if (_recMain.Valid) _recMain.Dispose();
            if (_recWait.Valid) _recWait.Dispose();
            if (_recGfxWait.Valid) _recGfxWait.Dispose();
            if (_recRender.Valid) _recRender.Dispose();
            if (_recGpu.Valid) _recGpu.Dispose();
        }

        private static ProfilerRecorder TryRecorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name, 1); }
            catch { return default; }
        }

        /// <summary>One frame: main-thread work less its waits for present, the render thread, the GPU, and the gap.</summary>
        private void SampleCost()
        {
            _cGap.Add(Time.unscaledDeltaTime * 1000.0);
            double m = _recMain.Valid && _recMain.Count > 0 && _recMain.LastValue > 0 ? _recMain.LastValue * 1e-6 : -1;
            double wPresent = _recWait.Valid && _recWait.Count > 0 && _recWait.LastValue >= 0 ? _recWait.LastValue * 1e-6 : 0;
            double wGfx = _recGfxWait.Valid && _recGfxWait.Count > 0 && _recGfxWait.LastValue >= 0 ? _recGfxWait.LastValue * 1e-6 : 0;
            if (m > 0) _cMain.Add(Math.Max(0.0, m - Math.Max(wPresent, wGfx)));
            if (_recRender.Valid && _recRender.Count > 0 && _recRender.LastValue > 0) _cRender.Add(_recRender.LastValue * 1e-6);
            if (_recGpu.Valid && _recGpu.Count > 0 && _recGpu.LastValue > 0) _cGpu.Add(_recGpu.LastValue * 1e-6);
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
            _clipOn = false;
            if (_costOn) StopCost(RagdollDirector.Instance);
            Debug.Log($"ffx selftest aeon-ko: {(ok ? "PASS" : "FAIL")} — {detail}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
