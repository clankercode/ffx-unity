#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B85 (<c>battle-menu-ux</c>) diagnostic and verification self-test (<c>--selftest-battle-ux=MODE</c>):
    /// captures before/after outline stills, dumps renderer/material/cloth/hidden-part/water diagnostics, and verifies
    /// target picking, party swap, and the Back tab across Classic and Remastered looks.
    /// </summary>
    internal sealed class BattleMenuUxSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, SwapMain = 0x1e, SwapSide = 0x1f, Defend = 0x2f;
        private const double Stall = 8;

        private string _mode = "";
        private string _shotDir = "";
        private int _phase, _frame, _shotSub;
        private double _started, _phaseAt, _nextTap, _readySince = -1;
        private uint _lastUpdate, _tapAt;
        private bool _finish, _dumped;
        private int _walkIndex;
        private readonly List<(int Actor, string Tag)> _targets = new();
        private int _captureWait;
        private string _pendingShot = "";
        private readonly StringBuilder _summary = new();
        private BattleWalkCheck? _mouse;
        private bool _spedUp;
        // Part 1 click / sin-fin / lock / cost & Part 2 swap state
        private int _p1Actor = -1, _p1InitialCursor = -1, _p1Chooser = -1, _p1Aims, _p1Confirms, _trackHoverActor = -1;
        private int _p2SwapIn = -1, _p2OldChooser = -1, _p2Rows, _p2PortraitsReady;
        private Rect _p2BasePanel;
        // lane B145: the reserve members' poses at the first picture of each look, to show their idles play
        private readonly System.Collections.Generic.List<(ushort Slot, string Model, int Motion, float Pose)> _p2Idles = new(), _p2IdlesLater = new();
        private string _p2IdleNote = "";
        private long _p2Plays;
        private int _p2Frames;
        private int _reopenClicks; // lane B284: Party clicks made for the reopen step
        // review B284: live reserve gear pieces before leaving the battle, and the win request it sends
        private long _reopenGearLive;
        private bool _winSent;
        private double _winAt;
        private Vector2 _p1Point;
        private int _lockCureParty, _lockCureEnemy, _lockAttackEnemy, _lockAttackParty, _lockDriftPassed;
        private int _lockSub, _lockChooser = -1, _lockWantActor = -1, _lockSweepStep;
        private bool _lockExpectParty, _lockUsedDrift, _lockConfirmedSeen, _lockMenuDumped, _lockSawActing;
        private uint _lockObservedMask;
        private double _lockClickAt, _lockLogAt;
        private Vector2 _lockWantPt;
        private readonly List<Vector2> _lockSweepPts = new();
        // Part 3 Back tab state
        private int _p3Stage, _p3Sub;
        private float _p3BaseTabsH;
        private bool _p3BaseRecorded;
        private FrameClip? _clip;
        private bool _clipOn;
        private int _clipTail = -1;
        private bool _costStarted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-battle-ux") == null) return;
            new GameObject("Battle Menu UX check").AddComponent<BattleMenuUxSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-battle-ux") ?? "").ToLowerInvariant();
            _shotDir = GameSettings.Arg("battle-ux-shots") ?? Path.Combine(Paths.Data, "battle-ux-shots");
            _shotDir = Path.GetFullPath(_shotDir);
            Directory.CreateDirectory(_shotDir);
            _started = Time.realtimeSinceStartupAsDouble;
            _phaseAt = _started;
            _mouse = new BattleWalkCheck { Skip = true };
            _mouse.Click(null, Vector2.zero);
            if (GameSettings.Arg("battle-ux-clip") is { } cdir)
            {
                string full = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);
                Directory.CreateDirectory(full);
                _clip = new FrameClip(full, 1500);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                StartCoroutine(RecordClip());
            }
        }

        private void OnDestroy()
        {
            _clip?.Close();
            _mouse?.Release();
            BattleTargetOutline.BenchmarkOff = false;
            BattleTargetOutline.Measure = false;
            if (_spedUp && GameHost.Instance?.Game is { } g) g.SetSpeed(1.0);
        }

        private IEnumerator RecordClip()
        {
            var end = new WaitForEndOfFrame();
            while (_clipTail != 0)
            {
                yield return end;
                if (_clip == null || !_clipOn) continue;
                if (GameHost.Instance?.View.Current is not { } s) continue;
                if (_clipTail > 0) _clipTail--;
                _clip.Frame(s.Update);
            }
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
                // Keep hover pointer locked onto a moving target (e.g. Sin's orbiting battle camera) without spamming Move every frame.
                if (_trackHoverActor >= 0 && ui.Battle.Outline.TryFindPanelPoint(_trackHoverActor,
                        ui.Battle.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height), out var trackedPt, out _)
                    && (trackedPt - _p1Point).sqrMagnitude > 16f)
                {
                    _p1Point = trackedPt;
                    _mouse?.Move(ui.Battle, trackedPt);
                }
                if (--_captureWait > 0) return;
                string path = Path.Combine(_shotDir, _pendingShot + ".png");
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log($"ffx battle-ux: shot {_pendingShot}.png (look={LiveLook.Label})");
                _pendingShot = "";
                _captureWait = 3;
                return;
            }
            if (_captureWait > 0) { _captureWait--; return; }

            if (_mode == "before-69" || _mode == "before-52" || _mode == "outlines"
                || _mode == "part1-click" || _mode == "part1-sin-fin" || _mode == "part1-lock" || _mode == "part1-cost"
                || _mode == "part2-swap" || _mode == "part2-disabled" || _mode == "part3-back")
                TickBefore(host, ui, s, now);
            else
                Finish(false, "unknown --selftest-battle-ux mode: " + _mode);
        }

        /// <summary>
        /// Lane B145: every staged reserve member that has an idle clip moved between the two pictures, and at least
        /// one plays a clip. The note names each member's motion ("c004 0x1006 moved").
        /// </summary>
        private bool ReserveIdlesMoved(out string note)
        {
            var line = new System.Text.StringBuilder();
            int playing = 0, still = 0;
            foreach (var a in _p2Idles)
            {
                float later = float.NaN;
                foreach (var b in _p2IdlesLater) if (b.Slot == a.Slot) { later = b.Pose; break; }
                bool moved = !float.IsNaN(later) && Mathf.Abs(later - a.Pose) > 1e-4f;
                if (a.Motion >= 0) { playing++; if (!moved) still++; }
                line.Append(line.Length > 0 ? ", " : "").Append(a.Model).Append(' ')
                    .Append(a.Motion >= 0 ? $"0x{a.Motion:x4}" : "rest").Append(moved ? " moved" : " still");
            }
            note = _p2Idles.Count == 0 ? "no staged reserve members" : line.ToString();
            return playing > 0 && still == 0;
        }

        private void TickBefore(GameHost host, Ui ui, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var m = s.Menus;
            var t = m.BattleTarget;

            // Phase 0: enter battle (loadpack directly or RequestBattle from devsave)
            if (_phase == 0)
            {
                if (s.World.Battle)
                {
                    if (_spedUp) { _spedUp = false; host.Game!.SetSpeed(1.0); }
                    if (s.Messages.Count > 0)
                    {
                        Tap(host, s, Confirm, now, 0.45);
                        return;
                    }
                    if (WorldReady(s) && m.BattleWindow != 0 && m.BattleDepth == 0 && data.View.ActingActor == BattleView.NoActor && now - _phaseAt > 1.5)
                    {
                        if (!_dumped) { _dumped = true; DumpDiagnostics(s, data, ui); }
                        _mouse?.Move(ui.Battle, new Vector2(2, 2));
                        if (_mode == "part1-lock") { _lockSub = 0; Go(70, now); return; }
                        if (_mode == "part2-swap") { _shotSub = 0; Go(40, now); return; }
                        if (_mode == "part2-disabled") { _shotSub = 0; Go(50, now); return; }
                        if (_mode == "part3-back") { _p3Stage = 0; _p3Sub = 0; _p3BaseRecorded = false; Go(80, now); return; }
                        Go(1, now);
                    }
                    return;
                }
                if (GameSettings.Arg("loadpack") != null)
                {
                    if (!_spedUp && s.World.Map != 0 && s.World.Map != 23)
                    {
                        _spedUp = true;
                        host.Game!.SetSpeed(4.0);
                    }
                    if (MovieView.Instance is { IsActive: true } mv) mv.Skip();
                    if (s.Messages.Count > 0) Tap(host, s, Confirm, now, 0.2);
                    if (_frame % 300 == 0)
                        Debug.Log($"ffx battle-ux: waiting loadpack map={s.World.Map} level={s.World.Level} battle={s.World.Battle} ctrl={s.World.PlayerControl} msgs={s.Messages.Count} story={s.World.Story} movie={MovieView.Instance?.IsActive ?? false}");
                    return;
                }
                if (!FieldReady(s, now) || _frame < 30) return;
                string[] parts = (GameSettings.Arg("battle") ?? "34,0,0").Split(',');
                if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
                { Finish(false, "bad --battle"); return; }
                if (GameSettings.Arg("party") is { Length: 16 } party)
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                    Debug.Log(host.Game!.SetBattleParty(bytes) ? $"ffx battle-ux: set party {party}" : "ffx battle-ux: set party failed");
                }
                if (!host.Game!.RequestBattle(f, g, n)) { Finish(false, "RequestBattle failed"); return; }
                _phaseAt = now;
                return;
            }

            if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.45); return; }

            // Phase 1: open Attack to enter target pick
            if (_phase == 1)
            {
                if (t.Open && ui.Battle.TargetOpen && now - _phaseAt > 0.8)
                {
                    DumpTargetBoxes(s, data, ui);
                    if (_mode == "part1-click") { Go(10, now); return; }
                    if (_mode == "part1-sin-fin") { Go(20, now); return; }
                    if (_mode == "part1-cost")
                    {
                        if (!_costStarted) { _costStarted = true; StartCoroutine(RunCostBenchmark(ui)); }
                        Go(30, now);
                        return;
                    }
                    BuildShotList(s, data);
                    _walkIndex = 0;
                    _shotSub = 0;
                    Go(2, now);
                    return;
                }
                if (m.BattleWindow != 0 && m.BattleDepth == 0 && data.View.ActingActor == BattleView.NoActor)
                {
                    if (m.BattleCursor != 0) Tap(host, s, CommandList.Up, now, 0.35);
                    else Tap(host, s, Confirm, now, 0.6);
                }
                if (now - _phaseAt > 20) Finish(false, "phase 1 stuck opening target window");
                return;
            }

            if (_mode == "part1-click") { TickPart1Click(host, ui, s, data, now); return; }
            if (_mode == "part1-sin-fin") { TickPart1SinFin(host, ui, s, data, now); return; }
            if (_mode == "part1-lock") { TickPart1Lock(host, ui, s, data, now); return; }
            if (_mode == "part1-cost") return;
            if (_mode == "part2-swap") { TickPart2Swap(host, ui, s, data, now); return; }
            if (_mode == "part2-disabled") { TickPart2Disabled(host, ui, s, data, now); return; }
            if (_mode == "part3-back") { TickPart3Back(host, ui, s, data, now); return; }

            // Phase 2: walk to each target in _targets, capture Remastered + Classic stills
            if (_phase == 2)
            {
                if (_walkIndex >= _targets.Count)
                {
                    if (_mode == "before-52") { Go(3, now); return; }
                    Finish(true, $"before-69 done: {_summary}");
                    return;
                }
                var want = _targets[_walkIndex];
                if (!t.Open) { Finish(false, $"target closed before capturing {want.Tag}"); return; }
                int wantSide = want.Actor >= BattlerInfo.FirstMonster ? 1 : 0;
                int layout = data.View.CursorType;
                var keys = AimWalk.Keys(layout);
                if (t.Side != wantSide)
                {
                    Tap(host, s, keys.Swap, now, 0.5);
                    if (now - _phaseAt > Stall) Finish(false, $"stuck swapping to side {wantSide} for {want.Tag} (layout={layout}, switchable={t.Switchable})");
                    return;
                }
                if (t.Character != want.Actor)
                {
                    Tap(host, s, keys.Forward, now, 0.45);
                    if (now - _phaseAt > Stall)
                    {
                        Debug.Log($"ffx battle-ux: skipping unreachable actor {want.Actor} ({want.Tag}), cursor at {t.Character}");
                        _walkIndex++; _shotSub = 0; _phaseAt = now;
                    }
                    return;
                }
                // On the desired actor! Capture Remastered (sub=0) then Classic (sub=1).
                string tag = GameSettings.Arg("battle-ux-tag") ?? _mode;
                if (_shotSub == 0)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = $"{tag}-{want.Tag}-remastered";
                    _captureWait = 12;
                    _shotSub = 1;
                    _phaseAt = now;
                    return;
                }
                if (_shotSub == 1)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = $"{tag}-{want.Tag}-classic";
                    _captureWait = 12;
                    _shotSub = 2;
                    _phaseAt = now;
                    return;
                }
                _summary.Append($"{want.Tag} ");
                _walkIndex++;
                _shotSub = 0;
                _phaseAt = now;
                return;
            }

            // Phase 3 (before-52): Cancel back to depth 0, test 'A' (0x1e) -> Change window 0xa -> Cancel, then Right -> 0xd -> Cancel
            if (_phase == 3)
            {
                if (t.Open || m.BattleDepth > 0)
                {
                    Tap(host, s, Cancel, now, 0.5);
                    if (now - _phaseAt > Stall) Finish(false, $"stuck returning to depth 0 (target={t.Open} depth={m.BattleDepth})");
                    return;
                }
                if (now - _phaseAt < 0.8) return;
                Debug.Log($"ffx battle-ux: at depth 0 (window=0x{m.BattleWindow:x}, actor={m.BattleCharacter}); tapping A (0x1e)");
                Tap(host, s, SwapMain, now, 0.5);
                Go(4, now);
                return;
            }
            if (_phase == 4)
            {
                var list = data.View.List;
                if (list.Open && list.Window == 0xa && now - _phaseAt > 0.6)
                {
                    var sb = new StringBuilder();
                    sb.Append($"ffx battle-ux: CHANGE WINDOW OPEN! depth={m.BattleDepth} window=0x{list.Window:x} cols={list.Columns} rows={list.Rows} count={list.Count} cursor={list.Cursor} valuePart={list.ValuePart}: ");
                    for (int i = 0; i < list.Count; i++)
                    {
                        var c = list.Cells[i];
                        sb.Append($"[{i}:id=0x{c.Id:x},usable={c.Usable},hasVal={c.HasValue},val={c.Value}] ");
                    }
                    Debug.Log(sb.ToString());
                    _summary.Append($"change0xa(count={list.Count}) ");
                    Tap(host, s, Cancel, now, 0.5);
                    Go(5, now);
                    return;
                }
                if (now - _phaseAt > Stall)
                {
                    Debug.Log($"ffx battle-ux: A (0x1e) did NOT open 0xa: depth={m.BattleDepth} win=0x{m.BattleWindow:x} listOpen={list.Open} listWin=0x{list.Window:x}");
                    Go(5, now);
                }
                return;
            }
            if (_phase == 5)
            {
                if (m.BattleDepth == 0 && !t.Open && now - _phaseAt > 0.6)
                {
                    Debug.Log($"ffx battle-ux: Cancel closed 0xa back to depth 0; testing Right -> 0xd");
                    Tap(host, s, CommandList.Right, now, 0.5);
                    Go(6, now);
                    return;
                }
                if (now - _phaseAt > Stall) Finish(false, $"Cancel did not close 0xa (depth={m.BattleDepth})");
                return;
            }
            if (_phase == 6)
            {
                var list = data.View.List;
                if (list.Open && list.Window == 0xd && now - _phaseAt > 0.6)
                {
                    Debug.Log($"ffx battle-ux: Right page 0xd open at depth={m.BattleDepth}; tapping Cancel (0x2d) to verify if 0xd responds");
                    Tap(host, s, Cancel, now, 0.5);
                    Go(7, now);
                    return;
                }
                if (now - _phaseAt > Stall) { Finish(true, $"before-52 done (no 0xd): {_summary}"); }
                return;
            }
            if (_phase == 7)
            {
                if (now - _phaseAt < 1.2) return;
                Debug.Log($"ffx battle-ux: 1.2s after Cancel on 0xd: depth={m.BattleDepth} win=0x{m.BattleWindow:x} listWin=0x{data.View.List.Window:x}");
                _summary.Append($"cancelOn0xd->depth{m.BattleDepth}");
                Finish(true, $"before-52 done: {_summary}");
            }
        }

        private void BuildShotList(Snapshot s, BattleData data)
        {
            _targets.Clear();
            if (GameSettings.Arg("battle-ux-actors") is { Length: > 0 } actorsArg)
            {
                foreach (string part in actorsArg.Split(','))
                {
                    string[] kv = part.Split(':');
                    if (kv.Length == 2 && int.TryParse(kv[0], out int id))
                        _targets.Add((id, kv[1]));
                    else if (int.TryParse(part, out int idOnly))
                        _targets.Add((idOnly, "actor" + idOnly));
                }
            }
            else if (_mode == "before-69")
            {
                // Find Sin's fin (largest monster / model m113) and party Lulu (5), Kimahri (3)
                int sinFin = -1;
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Dead || b.Index < BattlerInfo.FirstMonster) continue;
                    var a = BattleHudView.ActorOf(s, b.Index);
                    string name = data.Name(s, data.Text!, b.Index);
                    if (a != null && a.Model == "m113" || name.IndexOf("Sin", StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("scale", StringComparison.OrdinalIgnoreCase) < 0)
                    { sinFin = b.Index; break; }
                }
                if (sinFin >= 0) _targets.Add((sinFin, "sin-fin"));
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Dead || b.Index >= BattlerInfo.FirstMonster) continue;
                    if (b.Index == 5) _targets.Add((5, "lulu"));
                    else if (b.Index == 3) _targets.Add((3, "kimahri"));
                }
            }
            else
            {
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Dead || b.Index >= BattlerInfo.FirstMonster) continue;
                    if (b.Index == 5) _targets.Add((5, "lulu"));
                    else if (b.Index == 3) _targets.Add((3, "kimahri"));
                    else if (b.Index == 6) _targets.Add((6, "rikku"));
                }
            }
            Debug.Log($"ffx battle-ux: planned shots ({_targets.Count}): " + string.Join(", ", _targets.ConvertAll(x => $"{x.Tag}({x.Actor})")));
        }

        private void DumpDiagnostics(Snapshot s, BattleData data, Ui ui)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== BATTLE-UX DIAGNOSTICS ({_mode}) level={s.World.Level} map={s.World.Map} update={s.Update} ===");
            sb.Append("Save.Members: ");
            foreach (var mem in s.Save.Members)
                if (mem.Joined) sb.Append($"[{mem.Index}:HP={mem.Hp}/{mem.MaxHp},MP={mem.Mp}/{mem.MaxMp}] ");
            sb.AppendLine();

            sb.Append("Snapshot.Actors: ");
            var world = StateView3D.Instance;
            foreach (var a in s.Actors)
            {
                var mdl = world?.ActorModel(a.Slot);
                sb.Append($"[slot={a.Slot},kind={a.Kind},id={a.Id},model={a.Model},drawn={GameStateView.Drawn(a)},hasModel={mdl != null},active={mdl?.Root?.activeInHierarchy ?? false}] ");
            }
            sb.AppendLine();

            var block = new MaterialPropertyBlock();
            var mats = new List<Material>();
            int thresholdId = Shader.PropertyToID("_AlphaThreshold");
            int clothBaseId = Shader.PropertyToID("_ClothBase");
            int zWriteId = Shader.PropertyToID("_ZWrite");
            int cullId = Shader.PropertyToID("_Cull");
            int zTestId = Shader.PropertyToID("_ZTest");

            foreach (var b in s.Battlers)
            {
                if (!b.Exists) continue;
                var info = data.View.Find(b.Index);
                var a = BattleHudView.ActorOf(s, b.Index);
                string name = data.Text != null ? data.Name(s, data.Text, b.Index) : "?";
                sb.AppendLine($"Battler {b.Index} ({name}): dead={b.Dead} slot={a?.Slot ?? -1} model={a?.Model ?? "none"} viewSlot={info?.Slot ?? -1} left=0x{info?.Left ?? 0:x} head={info?.HasHead ?? false}");
                if (a != null && world != null && world.ActorModel(a.Slot) is { } inst)
                {
                    sb.AppendLine($"  Instance root={inst.Root.name} pos={inst.Root.transform.position:F2} rot={inst.Root.transform.eulerAngles:F1} scale={inst.Root.transform.lossyScale:F2} parts={inst.Parts.Count} cloth={inst.Cloth.Count}");
                    for (int p = 0; p < inst.Parts.Count; p++)
                    {
                        var part = inst.Parts[p];
                        var r = part.Renderer;
                        if (r == null) { sb.AppendLine($"    part[{p}]: null renderer"); continue; }
                        string extra = r is SkinnedMeshRenderer smr
                            ? $"SMR rootBone={(smr.rootBone ? smr.rootBone.name : "null")} bones={smr.bones.Length} offscreen={smr.updateWhenOffscreen} localBounds={smr.localBounds}"
                            : $"MR localPos={r.transform.localPosition:F2} localRot={r.transform.localEulerAngles:F1} localScale={r.transform.localScale:F2}";
                        sb.AppendLine($"    part[{p}] {r.name} enabled={r.enabled} active={r.gameObject.activeInHierarchy} bounds=({r.bounds.center:F2}, size={r.bounds.size:F2}) {extra}");
                        mats.Clear();
                        r.GetSharedMaterials(mats);
                        int subCount = part.Mesh != null ? part.Mesh.subMeshCount : mats.Count;
                        for (int k = 0; k < subCount; k++)
                        {
                            var mat = k < mats.Count ? mats[k] : null;
                            r.GetPropertyBlock(block, k);
                            float pbThresh = block.HasFloat(thresholdId) ? block.GetFloat(thresholdId) : -1f;
                            Vector4 pbCloth = block.HasVector(clothBaseId) ? block.GetVector(clothBaseId) : Vector4.zero;
                            int modelId = k < part.SubmeshModels.Length ? part.SubmeshModels[k] : -1;
                            string shName = mat != null && mat.shader != null ? mat.shader.name : "null";
                            float mThresh = mat != null && mat.HasProperty(thresholdId) ? mat.GetFloat(thresholdId) : -1f;
                            float mZW = mat != null && mat.HasProperty(zWriteId) ? mat.GetFloat(zWriteId) : -1f;
                            float mCull = mat != null && mat.HasProperty(cullId) ? mat.GetFloat(cullId) : -1f;
                            float mZT = mat != null && mat.HasProperty(zTestId) ? mat.GetFloat(zTestId) : -1f;
                            sb.AppendLine($"      sub[{k}] modelId={modelId} mat={mat?.name} shader={shName} q={mat?.renderQueue ?? -1} zW={mZW} zT={mZT} cull={mCull} thresh={mThresh:F2} pbThresh={pbThresh:F2} pbCloth=({pbCloth.x:F0},{pbCloth.y:F0})");
                        }
                    }
                    // Also check Pose diagnostics if available (shows HiddenParts mask + cloth description)
                    var poseSb = new StringBuilder();
                    if (world.DescribePose(a, poseSb)) sb.AppendLine($"  Pose: {poseSb}");
                }
            }

            // Dump water / map transparent renderers in the scene
            sb.AppendLine("--- Scene Water / Post-Transparent Renderers ---");
            var allRenderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            int waterCount = 0;
            foreach (var r in allRenderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                mats.Clear();
                r.GetSharedMaterials(mats);
                for (int k = 0; k < mats.Count; k++)
                {
                    var mat = mats[k];
                    if (mat == null || mat.shader == null) continue;
                    string sn = mat.shader.name;
                    bool interesting = sn.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0
                        || mat.name.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0
                        || mat.name.IndexOf("wave", StringComparison.OrdinalIgnoreCase) >= 0
                        || mat.renderQueue >= 2500 && sn == "FFXU/Classic/Map";
                    if (!interesting) continue;
                    if (++waterCount > 40) break;
                    float zw = mat.HasProperty(zWriteId) ? mat.GetFloat(zWriteId) : -1f;
                    float zt = mat.HasProperty(zTestId) ? mat.GetFloat(zTestId) : -1f;
                    float cu = mat.HasProperty(cullId) ? mat.GetFloat(cullId) : -1f;
                    sb.AppendLine($"  Water/Trans {r.name}[{k}]: mat={mat.name} shader={sn} q={mat.renderQueue} zW={zw} zT={zt} cull={cu} bounds=({r.bounds.center:F1}, size={r.bounds.size:F1})");
                }
                if (waterCount > 40) break;
            }
            Debug.Log(sb.ToString());
        }

        private void DumpTargetBoxes(Snapshot s, BattleData data, Ui ui)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== TARGET BOXES ({_mode}) side={s.Menus.BattleTarget.Side} cursor={s.Menus.BattleTarget.Character} layout={data.View.CursorType} ===");
            foreach (var (actor, box) in ui.Battle.Bodies)
                sb.AppendLine($"  Body {actor} ({data.Name(s, data.Text!, actor)}): rect=({box.xMin:F1},{box.yMin:F1}..{box.xMax:F1},{box.yMax:F1}) size=({box.width:F1}x{box.height:F1}) area={box.width * box.height:F0}");
            foreach (var (actor, box) in ui.Battle.OtherBodies)
                sb.AppendLine($"  Other {actor} ({data.Name(s, data.Text!, actor)}): rect=({box.xMin:F1},{box.yMin:F1}..{box.xMax:F1},{box.yMax:F1}) size=({box.width:F1}x{box.height:F1}) area={box.width * box.height:F0}");
            Debug.Log(sb.ToString());
        }

        private bool FieldReady(Snapshot s, double now)
        {
            if (s.World.Battle || s.World.Map == 0 || s.World.MapChange || !s.World.PlayerControl || s.Menus.EscMenu || s.Messages.Count > 0)
            { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.2;
        }

        private static bool WorldReady(Snapshot s) => StateView3D.Instance is { } w && w.MapLevel == s.World.Level;

        private void Tap(GameHost host, Snapshot s, int key, double now, double gap)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            host.TapUpdates(key, 2);
            _tapAt = s.Update;
            _nextTap = now + gap;
        }

        private void Go(int phase, double now) { _phase = phase; _phaseAt = now; }

        // ---- Part 1: hover highlights only -> click aims -> second click confirms ----

        private void TickPart1Click(GameHost host, Ui ui, Snapshot s, BattleData data, double now)
        {
            var view = ui.Battle;
            var t = s.Menus.BattleTarget;
            var o = view.Outline;
            string look = LiveLook.Classic ? "classic" : "remastered";
            var panel = view.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height);

            // Phase 10: wait for ID buffer readback, verify Y-orientation against screen boxes, pick non-current enemy
            if (_phase == 10)
            {
                if (!t.Open) { Finish(false, "part1-click: target closed before ID buffer arrived"); return; }
                if (!o.HasIdBuffer || o.IdReads < 2)
                {
                    if (now - _phaseAt > Stall) Finish(false, $"part1-click: ID readback never arrived (reads={o.IdReads})");
                    return;
                }
                // Empirical Y-orientation sanity check: drawn ID pixel must fall inside each visible body's screen box.
                var diag = new StringBuilder();
                int chosen = -1;
                Vector2 chosenPt = default;
                foreach (var (actor, box) in view.Bodies)
                {
                    bool found = o.TryFindPanelPoint(actor, panel, out var pt, out int px);
                    bool inBox = found && pt.x >= box.xMin - 24 && pt.x <= box.xMax + 24 && pt.y >= box.yMin - 24 && pt.y <= box.yMax + 24;
                    diag.Append($" actor={actor}(px={px}, pt={pt:F1}, box={box.center:F1}, inBox={inBox})");
                    if (found && !inBox)
                    {
                        Finish(false, $"part1-click: ID pixel Y/X mismatch for actor {actor}: idPt={pt:F1}, box=({box.xMin:F1},{box.yMin:F1}..{box.xMax:F1},{box.yMax:F1}), topDown={BattleTargetOutline.IdBufferTopDown}");
                        return;
                    }
                    if (found && actor != t.Character && chosen < 0) { chosen = actor; chosenPt = pt; }
                }
                Debug.Log($"ffx battle-ux: part1-click ID check ({o.IdWidth}x{o.IdHeight}, reads={o.IdReads}, topDown={BattleTargetOutline.IdBufferTopDown}):{diag}");
                if (chosen < 0) { Finish(false, $"part1-click: no non-current enemy found in ID buffer (cursor={t.Character}):{diag}"); return; }
                _p1Actor = chosen;
                _p1Point = chosenPt;
                _p1InitialCursor = t.Character;
                _p1Chooser = s.Menus.BattleCharacter;
                _p1Aims = BattleMenuView.BodyAims;
                _p1Confirms = BattleMenuView.BodyConfirms;
                _clipOn = true;
                _mouse!.Move(view, new Vector2(2, 2));
                Go(11, now);
                return;
            }
            // Phase 11: brief pause with initial aim, then hover target list row -> verify 0 aims & cursor unchanged
            if (_phase == 11)
            {
                if (now - _phaseAt < 0.5) return;
                // Find the row in target list corresponding to _p1Actor and hover it
                int wantRow = -1;
                string wantName = data.Name(s, data.Text!, _p1Actor);
                for (int i = 0; i < view.Targets.ShownRows; i++)
                    if (view.Targets.RowText(i) == wantName) { wantRow = i; break; }
                if (wantRow >= 0)
                {
                    _mouse!.Move(view, view.Targets.RowBound(wantRow).center);
                    Go(12, now);
                }
                else
                {
                    _mouse!.Move(view, _p1Point);
                    Go(13, now);
                }
                return;
            }
            // Phase 12: verify hovering target list row highlights _p1Actor without moving cursor
            if (_phase == 12)
            {
                if (t.Character != _p1InitialCursor) { Finish(false, $"part1-click: hovering target list row moved cursor from {_p1InitialCursor} to {t.Character}"); return; }
                if (now - _phaseAt < 0.5) return;
                if (view.HoveredTarget != _p1Actor) { Finish(false, $"part1-click: hovering target list row did not highlight {_p1Actor} (got {view.HoveredTarget})"); return; }
                Debug.Log($"ffx battle-ux: target list hover highlighted {_p1Actor} with cursor still {_p1InitialCursor}");
                _mouse!.Move(view, _p1Point);
                Go(13, now);
                return;
            }
            // Phase 13: hover 3D body of _p1Actor -> highlights only, 0 aims, cursor unchanged
            if (_phase == 13)
            {
                if (BattleMenuView.BodyAims != _p1Aims) { Finish(false, $"part1-click: hovering body {_p1Actor} sent aim"); return; }
                if (t.Character != _p1InitialCursor) { Finish(false, $"part1-click: hovering body {_p1Actor} moved cursor from {_p1InitialCursor} to {t.Character}"); return; }
                if (view.BodyHovered != _p1Actor)
                {
                    if (now - _phaseAt > Stall) Finish(false, $"part1-click: body hover never picked {_p1Actor} at {_p1Point:F1} (got {view.BodyHovered})");
                    return;
                }
                if (now - _phaseAt < 0.8) return;
                Debug.Log($"ffx battle-ux: body hover picked {_p1Actor} with 0 aims (cursor still {_p1InitialCursor})");
                _pendingShot = $"part1-hover-{look}";
                _captureWait = 2;
                Go(14, now);
                return;
            }
            // Phase 14: first click on _p1Actor -> aims, does NOT confirm
            if (_phase == 14)
            {
                _mouse!.Click(view, _p1Point);
                Go(15, now);
                return;
            }
            // Phase 15: wait for first click to aim at _p1Actor without confirming
            if (_phase == 15)
            {
                if (!t.Open) { Finish(false, $"part1-click: first click on non-current {_p1Actor} closed target pick instead of aiming"); return; }
                if (BattleMenuView.BodyConfirms != _p1Confirms) { Finish(false, $"part1-click: first click sent Confirm"); return; }
                if (t.Character != _p1Actor || view.AimWant >= 0)
                {
                    if (now - _phaseAt > Stall) Finish(false, $"part1-click: first click did not aim at {_p1Actor} (cursor={t.Character}, want={view.AimWant}, aims={BattleMenuView.BodyAims - _p1Aims})");
                    return;
                }
                if (now - _phaseAt < 0.9) return;
                Debug.Log($"ffx battle-ux: first click aimed {_p1Actor} (aims={BattleMenuView.BodyAims - _p1Aims}, confirms=0)");
                _pendingShot = $"part1-aimed-{look}";
                _captureWait = 2;
                Go(16, now);
                return;
            }
            // Phase 16: re-sample body point (camera may have moved!) and click a second time to confirm
            if (_phase == 16)
            {
                if (o.TryFindPanelPoint(_p1Actor, panel, out var fresh, out _)) _p1Point = fresh;
                _mouse!.Click(view, _p1Point);
                Go(17, now);
                return;
            }
            // Phase 17: verify second click confirms and action runs on _p1Actor
            if (_phase == 17)
            {
                if (data.View.ActingActor == _p1Chooser && (data.View.ActingTargets & (1u << _p1Actor)) != 0)
                {
                    if (BattleMenuView.BodyConfirms <= _p1Confirms) { Finish(false, "part1-click: action ran without body confirm"); return; }
                    Debug.Log($"ffx battle-ux: second click confirmed; action running on {_p1Actor} (targets=0x{data.View.ActingTargets:x})");
                    _clipTail = 60;
                    Go(18, now);
                    return;
                }
                if (now - _phaseAt > Stall) Finish(false, $"part1-click: second click on {_p1Actor} did not run action (open={t.Open}, cursor={t.Character}, acting={data.View.ActingActor}, confirms={BattleMenuView.BodyConfirms - _p1Confirms})");
                return;
            }
            if (_phase == 18)
            {
                if (_clip != null && _clipTail > 0 && now - _phaseAt < 3.0) return;
                Finish(true, $"part1-click ({look}): hover 0 aims -> first click aimed {_p1Actor} (0 confirms) -> second click confirmed & ran (clip={_clip?.Frames ?? 0} frames)");
            }
        }

        private void TickPart1SinFin(GameHost host, Ui ui, Snapshot s, BattleData data, double now)
        {
            var view = ui.Battle;
            var t = s.Menus.BattleTarget;
            var o = view.Outline;
            var panel = view.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height);

            // Phase 20: wait for ID buffer, check Sinscales vs Sin's fin
            if (_phase == 20)
            {
                if (!o.HasIdBuffer || o.IdReads < 2)
                {
                    if (now - _phaseAt > Stall) Finish(false, $"part1-sin-fin: ID readback never arrived (reads={o.IdReads})");
                    return;
                }
                // Find Sin's fin (23) bounding box and Sinscales (20, 21, 22)
                Rect sinBox = default;
                bool hasSin = false;
                foreach (var (a, b) in view.Bodies) if (a == 23) { sinBox = b; hasSin = true; }
                int sinscalesOk = 0;
                int overlapOk = 0;
                int emptyInsideSinBox = 0;
                var sb = new StringBuilder();
                foreach (var (actor, box) in view.Bodies)
                {
                    if (actor == 23) continue;
                    if (!o.TryFindPanelPoint(actor, panel, out var pt, out int px))
                    {
                        sb.Append($" scale {actor}: NO ID PIXELS;");
                        continue;
                    }
                    var scrPt = new Vector2(pt.x * Screen.width / panel.width, Screen.height - pt.y * Screen.height / panel.height);
                    o.TryPickAt(scrPt, Screen.width, Screen.height, out int idPick);
                    int oldBoxPick = BattleMenuView.BodyAt(view.Bodies, pt);
                    bool inSinBox = hasSin && sinBox.Contains(pt);
                    sb.Append($" scale {actor}({data.Name(s, data.Text!, actor)}): px={px} pt={pt:F1} idPick={idPick} oldBox={oldBoxPick} insideSinBox={inSinBox};");
                    if (idPick == actor) sinscalesOk++;
                    if (idPick == actor && inSinBox) overlapOk++;
                }
                // Also find empty space inside Sin's giant bounding box where old BodyAt returned 23 but ID pick returns -1!
                if (hasSin)
                {
                    for (int gy = 1; gy < 12; gy++)
                        for (int gx = 1; gx < 12; gx++)
                        {
                            var pt = new Vector2(
                                Mathf.Clamp(sinBox.xMin + sinBox.width * gx / 12f, 4, panel.width - 4),
                                Mathf.Clamp(sinBox.yMin + sinBox.height * gy / 12f, 4, panel.height - 4));
                            int oldPick = BattleMenuView.BodyAt(view.Bodies, pt);
                            var scrPt = new Vector2(pt.x * Screen.width / panel.width, Screen.height - pt.y * Screen.height / panel.height);
                            if (oldPick == 23 && o.TryPickAt(scrPt, Screen.width, Screen.height, out int idPick) && idPick == -1)
                                emptyInsideSinBox++;
                        }
                }
                Debug.Log($"ffx battle-ux: part1-sin-fin ({o.IdWidth}x{o.IdHeight}):{sb} emptyInsideSinBox={emptyInsideSinBox}");
                if (sinscalesOk < 2) { Finish(false, $"part1-sin-fin: only {sinscalesOk} Sinscale(s) picked by ID buffer:{sb}"); return; }
                if (emptyInsideSinBox == 0) { Finish(false, $"part1-sin-fin: no empty pixels found inside Sin's fin bounding box (sinBox={sinBox})"); return; }

                // Prefer a Sinscale whose drawn pixels sit inside Sin's giant bounding box (e.g. Sinscale B or C).
                _p1Actor = -1;
                foreach (var (actor, _) in view.Bodies)
                {
                    if (actor == 23 || !o.TryFindPanelPoint(actor, panel, out var pt, out _)) continue;
                    if (_p1Actor < 0 || (hasSin && sinBox.Contains(pt))) { _p1Actor = actor; _p1Point = pt; }
                }
                Go(21, now);
                return;
            }
            // Phase 21: walk cursor to Sin (23)
            if (_phase == 21)
            {
                if (t.Character != 23)
                {
                    Tap(host, s, AimWalk.Keys(data.View.CursorType).Forward, now, 0.45);
                    if (now - _phaseAt > Stall) Finish(false, $"part1-sin-fin: could not aim Sin (cursor={t.Character})");
                    return;
                }
                _mouse!.Move(view, new Vector2(2, 2));
                _shotSub = 0;
                Go(22, now);
                return;
            }
            // Phase 22: clean Sin's fin shots (no accidental hover fill!) then hover a Sinscale near Sin's fin!
            if (_phase == 22)
            {
                if (_shotSub == 0)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = "after-69-sin-fin-clean-remastered";
                    _captureWait = 12; _shotSub = 1; return;
                }
                if (_shotSub == 1)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = "after-69-sin-fin-clean-classic";
                    _captureWait = 12; _shotSub = 2; return;
                }
                if (_shotSub == 2)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _trackHoverActor = _p1Actor;
                    if (o.TryFindPanelPoint(_p1Actor, panel, out var pt, out _)) _p1Point = pt;
                    _mouse!.Move(view, _p1Point);
                    _shotSub = 3; _phaseAt = now; return;
                }
                if (_shotSub == 3)
                {
                    if (o.TryFindPanelPoint(_p1Actor, panel, out var pt, out _) && (pt - _p1Point).sqrMagnitude > 16f) { _p1Point = pt; _mouse!.Move(view, pt); }
                    if (view.BodyHovered != _p1Actor)
                    {
                        if (now - _phaseAt > Stall) Finish(false, $"part1-sin-fin: mouse over Sinscale {_p1Actor} at {_p1Point:F1} hovered {view.BodyHovered} instead");
                        return;
                    }
                    if (t.Character != 23) { Finish(false, $"part1-sin-fin: hovering Sinscale {_p1Actor} moved cursor off Sin (23) to {t.Character}"); return; }
                    _pendingShot = "part1-sinscale-hover-remastered";
                    _captureWait = 10; _shotSub = 4; return;
                }
                if (_shotSub == 4)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    if (o.TryFindPanelPoint(_p1Actor, panel, out var pt, out _) && (pt - _p1Point).sqrMagnitude > 16f) { _p1Point = pt; _mouse!.Move(view, pt); }
                    _pendingShot = "part1-sinscale-hover-classic";
                    _captureWait = 12; _shotSub = 5; return;
                }
                _trackHoverActor = -1;
                Finish(true, $"part1-sin-fin: Sinscale {_p1Actor} picked cleanly over Sin's fin (cursor stayed 23, hover={view.BodyHovered})");
            }
        }

        // ---- Part 2: Party swap button, live reserve list, and click-to-swap ----

        private void TickPart2Swap(GameHost host, Ui ui, Snapshot s, BattleData data, double now)
        {
            var view = ui.Battle;
            var m = s.Menus;
            var list = data.View.List;
            string tag = GameSettings.Arg("battle-ux-tag") ?? "16x9";

            // Phase 40: verify Party button is visible & enabled at depth 0, capture Remastered + Classic button shots
            if (_phase == 40)
            {
                if (!view.PartyButtonShown || !view.PartyButtonEnabled)
                {
                    if (now - _phaseAt > Stall)
                        Finish(false, $"part2-swap: Party button not ready (shown={view.PartyButtonShown}, enabled={view.PartyButtonEnabled}, swapStatus={data.View.SwapStatus}, reason={view.PartyButtonReason})");
                    return;
                }
                // Wait a steady 1.2 s at depth 0 (matching OverdriveSelfTest.Tabs) so the game's command window
                // finishes sliding in before clicking Party, and all CTB portraits finish rendering before the first shot.
                if (_shotSub == 0 && now - _phaseAt < 1.2) return;
                if (_shotSub == 0)
                {
                    _p2BasePanel = view.Panel.worldBound;
                    _p2OldChooser = m.BattleCharacter;
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = $"part2-button-{tag}-remastered";
                    _captureWait = 10; _shotSub = 1; return;
                }
                if (_shotSub == 1)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = $"part2-button-{tag}-classic";
                    _captureWait = 10; _shotSub = 2; return;
                }
                if (_shotSub == 2)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _captureWait = 6; _shotSub = 3; return;
                }
                var btnAt = view.PartyButton.worldBound.center;
                Debug.Log($"ffx battle-ux: part2-swap ({tag}) clicking Party button at {btnAt:F1} (panel={_p2BasePanel.width:F0}x{_p2BasePanel.height:F0}, chooser={_p2OldChooser}, reserveCount={data.View.ReserveCount})");
                _mouse!.Click(view, btnAt);
                _shotSub = 0;
                Go(41, now);
                return;
            }

            // Phase 41: wait for 0xa reserve list to open and all live portraits to become ready, capture both looks
            if (_phase == 41)
            {
                if (!view.ReserveOpen || list.Window != BattleMenuView.ChangeWindow || view.ReserveRowCount == 0)
                {
                    if (now - _phaseAt > Stall)
                        Finish(false, $"part2-swap: clicking Party button did not open 0xa (open={view.ReserveOpen}, depth={m.BattleDepth}, win=0x{list.Window:x}, clicks={BattleMenuView.PartyClicks})");
                    return;
                }
                if (view.ReserveReadyPortraits < view.ReserveRowCount && now - _phaseAt < 5.0) return;
                if (_shotSub == 0)
                {
                    _p2Rows = view.ReserveRowCount;
                    _p2PortraitsReady = view.ReserveReadyPortraits;
                    Debug.Log($"ffx battle-ux: part2-swap ({tag}) 0xa open with {_p2Rows} reserve row(s), {_p2PortraitsReady} portrait(s) ready, panel={view.Panel.worldBound.width:F0}x{view.Panel.worldBound.height:F0}");
                    if (_p2PortraitsReady < _p2Rows)
                    {
                        Finish(false, $"part2-swap: only {_p2PortraitsReady}/{_p2Rows} reserve portraits became ready ({BattleHudView.Current?.Portraits.Describe()})");
                        return;
                    }
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = $"part2-list-{tag}-remastered";
                    _captureWait = 10; _shotSub = 1; return;
                }
                // lane B145: a second picture of each look a moment later (the reserve idles have moved on)
                if (_shotSub == 1)
                {
                    StateView3D.Instance?.DescribeReserveIdles(_p2Idles);
                    _pendingShot = $"part2-list-{tag}-remastered-b";
                    _captureWait = 24; _shotSub = 2; return;
                }
                if (_shotSub == 2)
                {
                    StateView3D.Instance?.DescribeReserveIdles(_p2IdlesLater);
                    if (!ReserveIdlesMoved(out _p2IdleNote))
                    {
                        Finish(false, $"part2-swap: reserve idles did not play ({_p2IdleNote})");
                        return;
                    }
                    Debug.Log($"ffx battle-ux: part2-swap ({tag}) reserve idles: {_p2IdleNote}; framing {BattleHudView.Current?.Portraits.Describe()}");
                    // lane B145: --battle-ux-reserve-cost-seconds=S measures the idles with the swap screen open, then stops
                    if (GameSettings.Arg("battle-ux-reserve-cost-seconds") != null)
                    {
                        if (!_costStarted) { _costStarted = true; StartCoroutine(RunReserveCost()); }
                        _shotSub = 99; return;
                    }
                    if (GameSettings.Flag("battle-ux-x2-toggle"))
                    {
                        if (!_costStarted) { _costStarted = true; StartCoroutine(RunReserveX2Toggle(view, tag)); }
                        _shotSub = 99; return;
                    }
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = $"part2-list-{tag}-classic";
                    _captureWait = 10; _shotSub = 3; return;
                }
                if (_shotSub == 3)
                {
                    _pendingShot = $"part2-list-{tag}-classic-b";
                    _captureWait = 24; _shotSub = 4; return;
                }
                if (_shotSub == 4)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _captureWait = 6; _shotSub = 5; return;
                }
                if (_shotSub == 99) return; // the cost check finishes the run
                // Click the second row if available (tests walking cursor + Confirm), else row 0
                int pickRow = view.ReserveRowCount > 1 ? 1 : 0;
                _p2SwapIn = view.ReserveRowActor(pickRow);
                var rowAt = view.ReserveRowBound(pickRow).center;
                Debug.Log($"ffx battle-ux: part2-swap clicking reserve row {pickRow} (actor {_p2SwapIn}) at {rowAt:F1}");
                _mouse!.Click(view, rowAt);
                Go(42, now);
                return;
            }

            // Phase 42: verify the clicked reserve member joined the active battle party and replaced the old chooser
            if (_phase == 42)
            {
                bool swapInActive = false, oldChooserActive = false;
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Index >= BattlerInfo.FirstMonster) continue;
                    if (b.Index == _p2SwapIn) swapInActive = true;
                    if (b.Index == _p2OldChooser) oldChooserActive = true;
                }
                if (swapInActive && !oldChooserActive)
                {
                    // lane B145: with the swap screen shut no reserve idle plays (counted over the next 30 frames)
                    if (view.ReserveOpen) return;
                    _p2Plays = StateView3D.ReserveIdlePlays; _p2Frames = 0;
                    Go(43, now);
                    return;
                }
                if (now - _phaseAt > 12)
                    Finish(false, $"part2-swap: clicking reserve actor {_p2SwapIn} did not change party (swapInActive={swapInActive}, oldChooserActive={oldChooserActive}, reserveOpen={view.ReserveOpen})");
            }

            // Phase 43 (lane B145): the swap screen is shut; no reserve idle may play from now on
            if (_phase == 43)
            {
                if (++_p2Frames < 30) return;
                long played = StateView3D.ReserveIdlePlays - _p2Plays;
                if (played != 0)
                {
                    Finish(false, $"part2-swap: {played} reserve idle pose(s) played in 30 frames after the swap screen shut");
                    return;
                }
                // lane B284: --battle-ux-swap-reopen opens the list again on a later turn: the member just swapped out
                // (whose gear the game loaded) and those never active (whose gear it did not) all hold their weapons
                if (GameSettings.Flag("battle-ux-swap-reopen")) { _shotSub = 0; Go(44, now); return; }
                Finish(true, $"part2-swap ({tag}): Party button opened 0xa ({_p2Rows} rows, {_p2PortraitsReady}/{_p2Rows} portraits ready, idles {_p2IdleNote}), clicking row swapped {_p2OldChooser} -> {_p2SwapIn} cleanly, 0 idle poses after it shut");
            }

            // Phase 44 (lane B284): a later turn: open the Party list again
            if (_phase == 44)
            {
                if (!view.PartyButtonShown || !view.PartyButtonEnabled || m.BattleDepth != 0 || now - _phaseAt < 1.2)
                {
                    if (now - _phaseAt > 60)
                        Finish(false, $"part2-swap reopen: Party button not ready again (shown={view.PartyButtonShown}, enabled={view.PartyButtonEnabled}, depth={m.BattleDepth})");
                    return;
                }
                _mouse!.Click(view, view.PartyButton.worldBound.center);
                _reopenClicks++;
                Go(45, now);
                return;
            }

            // Phase 45 (lane B284): every reserve portrait, the swapped-out member's too, draws its weapon; both looks
            if (_phase == 45)
            {
                if (!view.ReserveOpen || list.Window != BattleMenuView.ChangeWindow || view.ReserveRowCount == 0)
                {
                    // the button can show a moment before the game takes input on the new turn: click again
                    if (now - _phaseAt > 2.5 && _reopenClicks < 8) { Go(44, now); return; }
                    if (now - _phaseAt > Stall) Finish(false, $"part2-swap reopen: 0xa did not open again ({_reopenClicks} clicks)");
                    return;
                }
                var portraits = BattleHudView.Current?.Portraits;
                if (portraits == null) return;
                if (_shotSub == 0)
                {
                    int reserve = 0, withGear = 0;
                    bool swappedOutShown = false;
                    string missing = "";
                    for (int r = 0; r < view.ReserveRowCount; r++)
                        if (view.ReserveRowActor(r) == _p2OldChooser) swappedOutShown = true;
                    for (int c = 0; c < BattlePortraits.Cells; c++)
                    {
                        if (!portraits.IsReadyReserve(c)) continue;
                        reserve++;
                        if (portraits.HeldDrawCount(c) > 0) withGear++;
                        else missing += " " + c;
                    }
                    if (!swappedOutShown || reserve < view.ReserveRowCount || withGear < reserve)
                    {
                        if (now - _phaseAt < 6.0) return;
                        Finish(false, $"part2-swap reopen: swapped-out {_p2OldChooser} listed={swappedOutShown}, ready {reserve}/{view.ReserveRowCount}, "
                            + $"with weapons {withGear}/{reserve} (cells{missing}) :: {StateView3D.Instance?.DescribeReserveGear()}");
                        return;
                    }
                    _p2Rows = reserve;
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = $"part2-reopen-{tag}-remastered";
                    _captureWait = 10; _shotSub = 1; return;
                }
                if (_shotSub == 1)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = $"part2-reopen-{tag}-classic";
                    _captureWait = 10; _shotSub = 2; return;
                }
                if (_shotSub == 2)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _captureWait = 6; _shotSub = 3; return;
                }
                Debug.Log($"ffx battle-ux: part2-swap reopen {StateView3D.Instance?.DescribeReserveGear()}");
                // review B284: leave the battle (win it) and check every reserve gear piece went with it
                _reopenGearLive = ReserveGearStage.Made - ReserveGearStage.Destroyed;
                _winSent = false;
                Go(46, now);
                return;
            }

            // Phase 46 (review B284): the battle won, back on the field: no reserve gear piece is left alive
            if (_phase == 46)
            {
                if (s.World.Battle)
                {
                    if (!_winSent || (now - _phaseAt > 4 && data.View.BattleActive && now - _winAt > 4))
                    {
                        // the request waits for a settled turn; shut the Party list first so the win is not taken as a pick
                        if (view.ReserveOpen) Tap(host, s, Cancel, now, 0.4);
                        else if (host.Game is { } g && g.RequestBattleWin()) { _winSent = true; _winAt = now; }
                    }
                    if (now - _phaseAt > 60)
                        Finish(false, $"part2-swap leave: the battle did not end ({StateView3D.Instance?.DescribeReserveGear()})");
                    return;
                }
                if (now - _phaseAt < 1.0) return;
                int left = StateView3D.Instance?.ReserveGear.Count ?? -1;
                long live = ReserveGearStage.Made - ReserveGearStage.Destroyed;
                if (left != 0 || live != 0)
                {
                    if (now - _phaseAt < 6.0) return;
                    Finish(false, $"part2-swap leave: {left} reserve gear pieces kept, {live} live (made {ReserveGearStage.Made}, "
                        + $"destroyed {ReserveGearStage.Destroyed}) after the battle :: {StateView3D.Instance?.DescribeReserveGear()}");
                    return;
                }
                Finish(true, $"part2-swap ({tag}): swapped {_p2OldChooser} -> {_p2SwapIn}; reopened list: {_p2Rows}/{_p2Rows} reserve portraits "
                    + $"hold their weapons, {_p2OldChooser} among them; left the battle: {_reopenGearLive} live gear pieces -> 0 "
                    + $"(made {ReserveGearStage.Made} = destroyed {ReserveGearStage.Destroyed})");
            }
        }

        /// <summary>Review B382: toggles FFX-2 models OFF/ON live while the battle swap-party list (0xa) is open.</summary>
        private IEnumerator RunReserveX2Toggle(BattleMenuView view, string tag)
        {
            var world = StateView3D.Instance;
            int rows = view.ReserveRowCount;
            IEnumerator WaitReadyAndMoving(string step, string expectYuna, string expectRikku)
            {
                double deadline = Time.realtimeSinceStartupAsDouble + 12.0;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    if (view.ReserveReadyPortraits >= rows && world != null)
                    {
                        world.DescribeReserveIdles(_p2Idles);
                        bool hasY = false, hasR = false;
                        for (int i = 0; i < _p2Idles.Count; i++)
                        {
                            if (string.Equals(_p2Idles[i].Model, expectYuna, StringComparison.OrdinalIgnoreCase)) hasY = true;
                            if (string.Equals(_p2Idles[i].Model, expectRikku, StringComparison.OrdinalIgnoreCase)) hasR = true;
                        }
                        if (hasY && hasR) break;
                    }
                    yield return null;
                }
                if (world == null || view.ReserveReadyPortraits < rows)
                { Finish(false, $"battle-ux x2-toggle {step}: portraits not ready ({view.ReserveReadyPortraits}/{rows})"); yield break; }
                world.DescribeReserveIdles(_p2Idles);
                for (int f = 0; f < 18; f++) yield return null;
                world.DescribeReserveIdles(_p2IdlesLater);
                if (!ReserveIdlesMoved(out string note))
                { Finish(false, $"battle-ux x2-toggle {step}: reserve idles stalled ({note})"); yield break; }
                Debug.Log($"ffx battle-ux: x2-toggle {step} OK ({note})");
            }

            // Initial ON -> toggle OFF once (warm pool) -> measure baseline -> 2 full OFF/ON cycles -> check no RT/GO leaks.
            Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("", "", true);
            yield return WaitReadyAndMoving("warm-off", "c002", "c007");
            if (_finish) yield break;
            Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("x2_c001", "x2_c026", true);
            yield return WaitReadyAndMoving("warm-on", "x2_c001", "x2_c026");
            if (_finish) yield break;

            int rts0 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int gos0 = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            for (int c = 0; c < 2; c++)
            {
                Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("", "", true);
                yield return WaitReadyAndMoving($"cycle{c}-off", "c002", "c007");
                if (_finish) yield break;
                Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("x2_c001", "x2_c026", true);
                yield return WaitReadyAndMoving($"cycle{c}-on", "x2_c001", "x2_c026");
                if (_finish) yield break;
            }
            int rts1 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int gos1 = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest(null, null, null);
            string summary = $"part2-swap live X2 toggle ({tag}, 2 cycles): rts {rts0}->{rts1}, gos {gos0}->{gos1}";
            Debug.Log("ffx battle-ux: " + summary);
            if (rts1 > rts0 || gos1 > gos0)
                Finish(false, "leaked during mid-battle X2 toggle: " + summary);
            else
                Finish(true, summary);
        }

        /// <summary>Lane B145: the idles with the swap screen open, playing and held (main-thread work, render, GPU).</summary>
        private IEnumerator RunReserveCost()
        {
            double phaseSeconds = 8.0;
            if (GameSettings.Arg("battle-ux-reserve-cost-seconds") is { } sArg && double.TryParse(sArg, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                phaseSeconds = Math.Clamp(parsed, 2.0, 30.0);
            int prevVsync = QualitySettings.vSyncCount, prevFps = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var rMain = Rec("CPU Main Thread Frame Time");
            var rWait = Rec("Gfx.WaitForPresentOnGfxThread");
            var rGfxWait = Rec("Gfx.WaitForGfxCommandsFromMainThread");
            var rFps = Rec("WaitForTargetFPS");
            var rRender = Rec("CPU Render Thread Frame Time");
            var rGpu = Rec("GPU Frame Time");
            var phases = new (string Name, bool On)[] { ("held-1", false), ("idle", true), ("held-2", false) };
            var sb = new StringBuilder();
            double offWork = 0, onWork = 0, offRender = 0, onRender = 0, offGpu = 0, onGpu = 0;
            int offCount = 0;
            // lane B284: the reserve gear's per-frame work (placing the worn weapons/armour) is timed on its own
            ReserveGearStage.Ticks = 0; ReserveGearStage.Bytes = 0; ReserveGearStage.Frames = 0;
            ReserveGearStage.Measure = true;
            try
            {
                foreach (var (name, on) in phases)
                {
                    StateView3D.ReserveIdleBenchOff = !on;
                    double warmEnd = Time.realtimeSinceStartupAsDouble + 1.0;
                    while (Time.realtimeSinceStartupAsDouble < warmEnd) yield return null;
                    long plays0 = StateView3D.ReserveIdlePlays;
                    var work = new List<double>(4096);
                    var render = new List<double>(4096);
                    var gpu = new List<double>(4096);
                    var gap = new List<double>(4096);
                    int frames = 0;
                    double endAt = Time.realtimeSinceStartupAsDouble + phaseSeconds;
                    while (Time.realtimeSinceStartupAsDouble < endAt)
                    {
                        yield return null;
                        frames++;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = LastMs(rMain);
                        if (m > 0) work.Add(Math.Max(0.0, m - (Math.Max(LastMsOr0(rWait), LastMsOr0(rGfxWait)) + LastMsOr0(rFps))));
                        double rt = LastMs(rRender);
                        if (rt > 0) render.Add(rt);
                        double g = LastMs(rGpu);
                        if (g > 0) gpu.Add(g);
                    }
                    long plays = StateView3D.ReserveIdlePlays - plays0;
                    string line = FormattableString.Invariant(
                        $"{name} ({phaseSeconds:F0}s uncapped, {frames} frames, {plays} poses played, {Screen.width}x{Screen.height}): mainWork {Stats(work)}, render {Stats(render)}, gpu {Stats(gpu)}, gap {Stats(gap)}");
                    Debug.Log("ffx battle-ux reserve cost: " + line);
                    sb.Append(sb.Length > 0 ? " | " : "").Append(line);
                    if (on) { onWork = Mean(work); onRender = Mean(render); onGpu = Mean(gpu); }
                    else { offWork += Mean(work); offRender += Mean(render); offGpu += Mean(gpu); offCount++; }
                }
            }
            finally
            {
                StateView3D.ReserveIdleBenchOff = false;
                ReserveGearStage.Measure = false;
                QualitySettings.vSyncCount = prevVsync;
                Application.targetFrameRate = prevFps;
                if (rMain.Valid) rMain.Dispose();
                if (rWait.Valid) rWait.Dispose();
                if (rGfxWait.Valid) rGfxWait.Dispose();
                if (rFps.Valid) rFps.Dispose();
                if (rRender.Valid) rRender.Dispose();
                if (rGpu.Valid) rGpu.Dispose();
            }
            if (offCount > 0) { offWork /= offCount; offRender /= offCount; offGpu /= offCount; }
            string delta = FormattableString.Invariant(
                $"delta (idle - held): mainWork {onWork - offWork:+0.000;-0.000;0.000} ms, render {onRender - offRender:+0.000;-0.000;0.000} ms, gpu {onGpu - offGpu:+0.000;-0.000;0.000} ms");
            long gearFrames = Math.Max(1, ReserveGearStage.Frames);
            string gearBytes = ReserveGearStage.Bytes < 0 ? "n/a"
                : (ReserveGearStage.Bytes / (double)gearFrames).ToString("0.00", CultureInfo.InvariantCulture);
            delta += FormattableString.Invariant(
                $"; reserve gear {ReserveGearStage.Ticks * 1000.0 / Stopwatch.Frequency / gearFrames:0.0000} ms/frame, {gearBytes} B/frame over {ReserveGearStage.Frames} frames, {ReserveGearStage.Made - ReserveGearStage.Destroyed} pieces live");
            Debug.Log("ffx battle-ux reserve cost: " + delta);
            Finish(true, $"part2-swap reserve cost ({LiveLook.Label}, idles {_p2IdleNote}): {delta}");
        }

        private void TickPart2Disabled(GameHost host, Ui ui, Snapshot s, BattleData data, double now)
        {
            var view = ui.Battle;
            string tag = GameSettings.Arg("battle-ux-tag") ?? "disabled";
            if (_phase == 50)
            {
                if (!view.PartyButtonShown || view.PartyButtonEnabled)
                {
                    if (now - _phaseAt > Stall)
                        Finish(false, $"part2-disabled: expected greyed Party button (shown={view.PartyButtonShown}, enabled={view.PartyButtonEnabled}, status={data.View.SwapStatus})");
                    return;
                }
                if (_shotSub == 0 && now - _phaseAt < 1.2) return;
                if (_shotSub == 0)
                {
                    _p2BasePanel = view.Panel.worldBound;
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = $"part2-{tag}-remastered";
                    _captureWait = 10; _shotSub = 1; return;
                }
                if (_shotSub == 1)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = $"part2-{tag}-classic";
                    _captureWait = 10; _shotSub = 2; return;
                }
                // Click the greyed button and prove it sends nothing and keeps 0xa closed
                int beforeClicks = BattleMenuView.PartyClicks;
                _mouse!.Click(view, view.PartyButton.worldBound.center);
                _p1Aims = beforeClicks;
                Go(51, now);
                return;
            }
            if (_phase == 51)
            {
                if (now - _phaseAt < 0.8) return;
                if (view.ReserveOpen || BattleMenuView.PartyClicks != _p1Aims)
                {
                    Finish(false, $"part2-disabled: greyed Party button responded to click (reserveOpen={view.ReserveOpen}, clicks={BattleMenuView.PartyClicks - _p1Aims})");
                    return;
                }
                Finish(true, $"part2-disabled ({tag}): Party button greyed with reason '{view.PartyButtonReason}' (status={data.View.SwapStatus}, panel={_p2BasePanel.width:F0}x{_p2BasePanel.height:F0}), click ignored");
            }
        }

        // ---- Part 1 confirm-lock live check (owner bug 2026-12-06 18:52) ----

        private static int FindCommandRow(Snapshot s, BattleData data, CommandList list, string needle, out bool locked)
        {
            locked = false;
            if (!list.Open || data.Text == null) return -1;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list.Cells[i];
                if (c.Blank) continue;
                string name = BattleMenuView.RowName(s, data.Text, c.Id);
                if (name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    locked = c.Locked;
                    return i;
                }
            }
            return -1;
        }

        private static bool TryActorPanelPoint(BattleMenuView view, Rect panel, int actor, out Vector2 pt)
        {
            if (view.Outline.TryFindPanelPoint(actor, panel, out pt, out _)) return true;
            foreach (var (a, b) in view.Bodies) if (a == actor) { pt = b.center; return true; }
            foreach (var (a, b) in view.OtherBodies) if (a == actor) { pt = b.center; return true; }
            pt = default;
            return false;
        }

        private void TickPart1Lock(GameHost host, Ui ui, Snapshot s, BattleData data, double now)
        {
            var view = ui.Battle;
            var m = s.Menus;
            var t = m.BattleTarget;
            var list = data.View.List;
            int wantCures = GameSettings.Int("lock-cures", 10);
            int wantAttacks = GameSettings.Int("lock-attacks", 3);

            // Phase 70: navigate to Wht Magic -> Cure on Yuna's turn, or Attack on another party member's turn.
            if (_phase == 70)
            {
                if (_lockCureParty >= wantCures && _lockAttackEnemy >= wantAttacks)
                {
                    Finish(true, $"part1-lock: Cure on party {_lockCureParty}/{_lockCureParty + _lockCureEnemy} (0 on enemies), " +
                        $"Attack on enemy {_lockAttackEnemy}/{_lockAttackEnemy + _lockAttackParty} (0 on party), " +
                        $"press-drift-release {_lockDriftPassed} ok");
                    return;
                }
                if (data.View.ActingActor != BattleView.NoActor) { _phaseAt = now; return; }

                if (t.Open && view.TargetOpen)
                {
                    _lockSub = 0;
                    _lockWantActor = -1;
                    _lockObservedMask = 0;
                    _lockConfirmedSeen = false;
                    _lockSawActing = false;
                    Go(71, now);
                    return;
                }

                if (m.BattleWindow == 0 || m.BattleIds.Length < 2) return;

                // Wait 0.5s after menu opens so the game's window accepts keys cleanly
                if (now - _phaseAt < 0.5) return;

                if (now - _lockLogAt > 4.0)
                {
                    _lockLogAt = now;
                    Debug.Log($"ffx battle-ux: part1-lock p70 chooser={m.BattleCharacter} depth={m.BattleDepth} cur={m.BattleCursor} listOpen={list.Open} listDepth={list.Depth} listCount={list.Count} tOpen={t.Open} cures={_lockCureParty} atks={_lockAttackEnemy}");
                }

                if (!_lockMenuDumped && list.Open && list.Depth == 0 && data.Text != null)
                {
                    _lockMenuDumped = true;
                    var sb = new StringBuilder($"ffx battle-ux: part1-lock chooser={m.BattleCharacter} depth=0 cmds:");
                    for (int i = 0; i < list.Count; i++)
                    {
                        var c = list.Cells[i];
                        if (!c.Blank) sb.Append($" [{i}:{BattleMenuView.RowName(s, data.Text, c.Id)}{(c.Locked ? "(LOCKED)" : "")}]");
                    }
                    Debug.Log(sb.ToString());
                }

                // If Yuna (actor 1) is NOT in the active party on this turn and Attack is locked (e.g. Garuda tutorial),
                // or if Yuna is choosing:
                if (m.BattleCharacter == 1)
                {
                    if (m.BattleDepth == 0)
                    {
                        int wm = FindCommandRow(s, data, list, "Wht Magic", out bool wmLocked);
                        if (wm < 0) wm = FindCommandRow(s, data, list, "White Magic", out wmLocked);
                        if (wm < 0 || wmLocked)
                        {
                            if (now - _phaseAt > Stall)
                                Finish(false, $"part1-lock: Yuna Wht Magic unavailable (row={wm}, locked={wmLocked})");
                            return;
                        }
                        _lockExpectParty = true;
                        _lockChooser = 1;
                        int cur = list.Open && list.Depth == 0 ? list.Cursor : m.BattleCursor;
                        if (cur != wm) Tap(host, s, cur < wm ? CommandList.Down : CommandList.Up, now, 0.3);
                        else Tap(host, s, Confirm, now, 0.45);
                        return;
                    }
                    if (m.BattleDepth >= 1 && list.Open && list.Depth == m.BattleDepth)
                    {
                        int cure = FindCommandRow(s, data, list, "Cure", out bool cureLocked);
                        if (cure < 0 || cureLocked)
                        {
                            if (now - _phaseAt > Stall)
                                Finish(false, $"part1-lock: Cure unavailable (row={cure}, locked={cureLocked}, depth={m.BattleDepth})");
                            return;
                        }
                        _lockExpectParty = true;
                        _lockChooser = 1;
                        int cur = list.Cursor;
                        int step = CommandList.Step(cur, cure, Math.Max(1, list.Columns), list.Count);
                        if (step != 0) Tap(host, s, step, now, 0.3);
                        else Tap(host, s, Confirm, now, 0.45);
                        return;
                    }
                }
                else
                {
                    // Another party member's turn: Attack until we have enough Attack checks (keeping the last fiend alive
                    // until all 10 Cures finish), otherwise Defend (Triangle) to advance quickly back to Yuna.
                    bool attackLocked = list.Open && list.Depth == 0 && list.Count > 0 && list.Cells[0].Locked;
                    if (attackLocked)
                    {
                        Tap(host, s, Defend, now, 0.5);
                        return;
                    }
                    bool wantMoreAttacks = _lockAttackEnemy < wantAttacks;
                    if (!wantMoreAttacks)
                    {
                        Tap(host, s, Defend, now, 0.5);
                        return;
                    }
                    _lockExpectParty = false;
                    _lockChooser = m.BattleCharacter;
                    if (m.BattleDepth > 0) { Tap(host, s, Cancel, now, 0.4); return; }
                    int cur = list.Open && list.Depth == 0 ? list.Cursor : m.BattleCursor;
                    if (cur != 0) Tap(host, s, CommandList.Up, now, 0.3);
                    else Tap(host, s, Confirm, now, 0.45);
                    return;
                }
                if (now - _phaseAt > 15)
                    Finish(false, $"part1-lock: stuck in phase 70 (chooser={m.BattleCharacter}, depth={m.BattleDepth}, cures={_lockCureParty}, attacks={_lockAttackEnemy})");
                return;
            }

            // Phase 71: target window open — aim wanted battler by mouse, confirming click (or press-drift-release),
            // then sweep pointer across opposite-side bodies until the game executes the command.
            if (_phase == 71)
            {
                if (data.View.ActingActor == _lockChooser && data.View.ActingTargets != 0)
                    _lockObservedMask = data.View.ActingTargets;
                if (view.ConfirmLocked) _lockConfirmedSeen = true;

                var panel = view.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height);

                if (_lockSub == 0)
                {
                    if (!t.Open) { Go(70, now); return; }
                    if (now - _phaseAt < 0.35) return;
                    // Build intended target and opposite-side sweep targets
                    var candidates = new List<int>();
                    _lockSweepPts.Clear();
                    foreach (var b in s.Battlers)
                    {
                        if (!b.Exists || b.Dead) continue;
                        bool isParty = b.Index < BattlerInfo.FirstMonster;
                        if (isParty == _lockExpectParty)
                        {
                            if (TryActorPanelPoint(view, panel, b.Index, out _)) candidates.Add(b.Index);
                        }
                        else
                        {
                            if (TryActorPanelPoint(view, panel, b.Index, out var oppPt)) _lockSweepPts.Add(oppPt);
                        }
                    }
                    if (candidates.Count == 0 || _lockSweepPts.Count == 0)
                    {
                        if (now - _phaseAt > Stall)
                            Finish(false, $"part1-lock: no target/sweep points (candidates={candidates.Count}, sweep={_lockSweepPts.Count})");
                        return;
                    }
                    int idx = (_lockExpectParty ? _lockCureParty : _lockAttackEnemy) % candidates.Count;
                    _lockWantActor = candidates[idx];
                    TryActorPanelPoint(view, panel, _lockWantActor, out _lockWantPt);

                    if (t.Character != _lockWantActor)
                    {
                        // Aim by mouse (first click aims without confirming)
                        if (now >= _nextTap)
                        {
                            _mouse!.Click(view, _lockWantPt);
                            _nextTap = now + 1.0;
                        }
                        if (now - _phaseAt > Stall)
                            Finish(false, $"part1-lock: could not aim actor {_lockWantActor} by mouse (cursor={t.Character})");
                        return;
                    }
                    _mouse!.MoveNow(view, _lockWantPt);
                    _lockSub = 1;
                    _phaseAt = now;
                    return;
                }

                if (_lockSub == 1)
                {
                    if (!t.Open) { Go(72, now); return; }
                    if (now - _phaseAt < 0.12) return;
                    // Refresh exact points right before the confirming click
                    if (TryActorPanelPoint(view, panel, _lockWantActor, out var freshPt)) _lockWantPt = freshPt;
                    _lockUsedDrift = _lockExpectParty ? (_lockCureParty >= 7) : ((_lockAttackEnemy & 1) == 1);
                    if (_lockUsedDrift)
                        _mouse!.PressDriftRelease(view, _lockWantPt, _lockSweepPts[0]);
                    else
                        _mouse!.Click(view, _lockWantPt);
                    _lockClickAt = now;
                    _lockSweepStep = 0;
                    _lockSub = 2;
                    _phaseAt = now;
                    return;
                }

                // _lockSub == 2: right after the confirming click, sweep pointer across opposite-side bodies until action starts
                bool readyToSweep = _lockUsedDrift ? (now - _lockClickAt > 0.14) : (view.ConfirmLocked || now - _lockClickAt > 0.17);
                if (readyToSweep && _lockSweepPts.Count > 0)
                {
                    var sp = _lockSweepPts[_lockSweepStep++ % _lockSweepPts.Count];
                    _mouse!.MoveNow(view, sp);
                    // While ConfirmLocked, even an explicit click on an opposite-side actor must return None and send nothing.
                    if (view.ConfirmLocked && _lockSweepStep == 2)
                    {
                        int oppActor = _lockExpectParty ? BattlerInfo.FirstMonster : 0;
                        if (view.ClickTarget(oppActor, fromBody: true) != BattleMenuView.TargetClickAction.None)
                        {
                            Finish(false, $"part1-lock: ClickTarget({oppActor}) was NOT blocked while ConfirmLocked!");
                            return;
                        }
                    }
                }

                if (!t.Open || data.View.ActingActor == _lockChooser)
                {
                    if (data.View.ActingActor == _lockChooser) _lockSawActing = true;
                    Go(72, now);
                    return;
                }
                if (now - _phaseAt > Stall)
                    Finish(false, $"part1-lock: confirming click did not execute action (want={_lockWantActor}, cursor={t.Character}, locked={view.ConfirmLocked}, drift={_lockUsedDrift})");
                return;
            }

            // Phase 72: observe ActingTargets from COMMAND_CUE, verify ZERO cross-side leaks, wait for turn to finish
            if (_phase == 72)
            {
                if (data.View.ActingActor == _lockChooser)
                {
                    _lockSawActing = true;
                    if (data.View.ActingTargets != 0) _lockObservedMask = data.View.ActingTargets;
                }
                // Wait until the game finishes the action animation (saw ActingActor -> back to NoActor), or 3s fallback.
                bool doneActing = data.View.ActingActor == BattleView.NoActor && !t.Open
                    && ((_lockSawActing && now - _phaseAt > 0.25) || now - _phaseAt > 3.0);
                if (!doneActing)
                {
                    if (now - _phaseAt > 15)
                        Finish(false, $"part1-lock: timed out waiting for action to finish (acting={data.View.ActingActor}, mask=0x{_lockObservedMask:x})");
                    return;
                }
                uint mask = _lockObservedMask != 0 ? _lockObservedMask : BattleMenuView.AimConfirmedMask;
                bool hitParty = (mask & 0x00ffu) != 0;
                bool hitEnemy = (mask & ~0x00ffu) != 0;
                bool hitWanted = _lockWantActor >= 0 && _lockWantActor < 32 && (mask & (1u << _lockWantActor)) != 0;

                if (_lockExpectParty)
                {
                    if (hitEnemy || !hitParty || !hitWanted)
                    {
                        _lockCureEnemy++;
                        Finish(false, $"part1-lock: Cure #{_lockCureParty + 1} hit wrong target! mask=0x{mask:x} (want party {_lockWantActor}, locked={_lockConfirmedSeen}, drift={_lockUsedDrift})");
                        return;
                    }
                    _lockCureParty++;
                    if (_lockUsedDrift) _lockDriftPassed++;
                    Debug.Log($"ffx battle-ux: part1-lock Cure {_lockCureParty}/{wantCures} landed on party {_lockWantActor} (mask=0x{mask:x}, locked={_lockConfirmedSeen}, drift={_lockUsedDrift})");
                }
                else
                {
                    if (hitParty || !hitEnemy || !hitWanted)
                    {
                        _lockAttackParty++;
                        Finish(false, $"part1-lock: Attack #{_lockAttackEnemy + 1} hit wrong target! mask=0x{mask:x} (want enemy {_lockWantActor}, locked={_lockConfirmedSeen}, drift={_lockUsedDrift})");
                        return;
                    }
                    _lockAttackEnemy++;
                    if (_lockUsedDrift) _lockDriftPassed++;
                    Debug.Log($"ffx battle-ux: part1-lock Attack {_lockAttackEnemy} landed on enemy {_lockWantActor} (mask=0x{mask:x}, locked={_lockConfirmedSeen}, drift={_lockUsedDrift})");
                }
                Go(70, now);
            }
        }

        // ---- Part 3: '< Back' tab in every submenu Cancel backs out of ----

        private void TickPart3Back(GameHost host, Ui ui, Snapshot s, BattleData data, double now)
        {
            var view = ui.Battle;
            var m = s.Menus;
            var t = m.BattleTarget;
            var list = data.View.List;
            int wantActor = GameSettings.Int("back-actor", 5); // Lulu on devsave 52 has Item, Blk Magic, Attack, Party, Equip->Weapon

            // Phase 80: wait for wantActor's turn at depth 0, verify Back hidden at depth 0, then open each stage's submenu.
            if (_phase == 80)
            {
                if (data.View.ActingActor != BattleView.NoActor) { _phaseAt = now; return; }
                if (_p3Stage == 2 && t.Open && view.TargetOpen) { _p3Sub = 0; Go(81, now); return; }
                if (m.BattleWindow == 0 || m.BattleIds.Length < 2) return;
                if (now - _phaseAt < 1.2) return;

                if (m.BattleCharacter != wantActor)
                {
                    // Pass non-target turns with Defend (Triangle) until Lulu's turn.
                    if (m.BattleDepth > 0 || t.Open) Tap(host, s, Cancel, now, 0.4);
                    else Tap(host, s, Defend, now, 0.5);
                    return;
                }

                if (!_p3BaseRecorded)
                {
                    if (m.BattleDepth != 0 || t.Open) { Tap(host, s, Cancel, now, 0.4); return; }
                    if (view.BackTabShown) { Finish(false, "part3-back: Back tab should be hidden at depth 0"); return; }
                    _p3BaseTabsH = view.TabsElement.worldBound.height;
                    _p3BaseRecorded = true;
                    Debug.Log($"ffx battle-ux: part3-back depth=0 baseline tabsHeight={_p3BaseTabsH:F1}px chooser={m.BattleCharacter}");
                }

                // Stage 0: Items, Stage 1: Blk Magic, Stage 2: Target (Attack), Stage 3: Party (0xa), Stage 4: Equip (0xd) -> Weapon (depth 2)
                if (_p3Stage == 0)
                {
                    if (m.BattleDepth == 1 && !t.Open) { _p3Sub = 0; Go(81, now); return; }
                    int row = FindCommandRow(s, data, list, "Item", out _);
                    if (row < 0) { if (now - _phaseAt > Stall) Finish(false, "part3-back: Item row not found"); return; }
                    int cur = list.Open && list.Depth == 0 ? list.Cursor : m.BattleCursor;
                    if (cur != row) Tap(host, s, cur < row ? CommandList.Down : CommandList.Up, now, 0.3);
                    else Tap(host, s, Confirm, now, 0.5);
                    return;
                }
                if (_p3Stage == 1)
                {
                    if (m.BattleDepth == 1 && !t.Open) { _p3Sub = 0; Go(81, now); return; }
                    int row = FindCommandRow(s, data, list, "Blk Magic", out _);
                    if (row < 0) row = FindCommandRow(s, data, list, "Black Magic", out _);
                    if (row < 0) { if (now - _phaseAt > Stall) Finish(false, "part3-back: Blk Magic row not found"); return; }
                    int cur = list.Open && list.Depth == 0 ? list.Cursor : m.BattleCursor;
                    if (cur != row) Tap(host, s, cur < row ? CommandList.Down : CommandList.Up, now, 0.3);
                    else Tap(host, s, Confirm, now, 0.5);
                    return;
                }
                if (_p3Stage == 2)
                {
                    if (t.Open && view.TargetOpen) { _p3Sub = 0; Go(81, now); return; }
                    int cur = list.Open && list.Depth == 0 ? list.Cursor : m.BattleCursor;
                    if (cur != 0) Tap(host, s, CommandList.Up, now, 0.3);
                    else Tap(host, s, Confirm, now, 0.5);
                    return;
                }
                if (_p3Stage == 3)
                {
                    if (view.ReserveOpen && list.Window == BattleMenuView.ChangeWindow) { _p3Sub = 0; Go(81, now); return; }
                    if (now >= _nextTap)
                    {
                        _mouse!.Click(view, view.PartyButton.worldBound.center);
                        _nextTap = now + 1.2;
                    }
                    if (now - _phaseAt > Stall) Finish(false, "part3-back: clicking Party button did not open 0xa");
                    return;
                }
                if (_p3Stage == 4)
                {
                    // Open Equip (0xd, depth 1) -> assert Back hidden -> open Weapon (depth 2) -> go to Phase 81
                    if (m.BattleDepth == 2 && !t.Open) { _p3Sub = 0; Go(81, now); return; }
                    if (m.BattleDepth == 0)
                    {
                        if (now >= _nextTap)
                        {
                            _mouse!.Click(view, view.TabOf(BattleMenuView.PageTab.Right).worldBound.center);
                            _nextTap = now + 1.2;
                        }
                    }
                    else if (m.BattleDepth == 1 && list.Open && list.Window == BattleMenuView.RightWindow)
                    {
                        if (view.BackTabShown) { Finish(false, "part3-back: Back tab should be hidden on depth-1 Equip side page (0xd)"); return; }
                        int cur = list.Cursor;
                        if (cur != 0) Tap(host, s, CommandList.Up, now, 0.3);
                        else Tap(host, s, Confirm, now, 0.5);
                    }
                    if (now - _phaseAt > 12) Finish(false, $"part3-back: stuck opening Weapon depth 2 (depth={m.BattleDepth}, win=0x{list.Window:x})");
                    return;
                }
                Finish(true, $"part3-back: Back tab verified on Items, Blk Magic, Target, Party (0xa), and Weapon (depth 2); hidden at depth 0 & 0xd (tabs height steady {_p3BaseTabsH:F1}px)");
                return;
            }

            // Phase 81: verify Back tab shown & tab row height steady, capture Remastered + Classic stills, then click '< Back'
            if (_phase == 81)
            {
                if (now - _phaseAt < 0.6) return;
                string stageName = _p3Stage switch { 0 => "items", 1 => "magic", 2 => "target", 3 => "party", _ => "weapon" };
                if (!view.BackTabShown)
                {
                    if (now - _phaseAt > Stall) Finish(false, $"part3-back ({stageName}): Back tab not shown (depth={m.BattleDepth}, win=0x{list.Window:x}, target={t.Open})");
                    return;
                }
                float h = view.TabsElement.worldBound.height;
                if (Mathf.Abs(h - _p3BaseTabsH) > 0.5f)
                {
                    Finish(false, $"part3-back ({stageName}): tab row height jumped from {_p3BaseTabsH:F1}px to {h:F1}px");
                    return;
                }
                if (_p3Sub == 0)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _pendingShot = $"part3-back-{stageName}-remastered";
                    _captureWait = 10; _p3Sub = 1; return;
                }
                if (_p3Sub == 1)
                {
                    LiveLook.Set(true, "selftest-battle-ux");
                    _pendingShot = $"part3-back-{stageName}-classic";
                    _captureWait = 10; _p3Sub = 2; return;
                }
                if (_p3Sub == 2)
                {
                    LiveLook.Set(false, "selftest-battle-ux");
                    _captureWait = 6; _p3Sub = 3; return;
                }
                var pt = view.BackTab.worldBound.center;
                Debug.Log($"ffx battle-ux: part3-back ({stageName}) clicking Back tab at {pt:F1} (tabsH={h:F1}px, depth={m.BattleDepth}, win=0x{list.Window:x})");
                _mouse!.Click(view, pt);
                Go(82, now);
                return;
            }

            // Phase 82: verify clicking '< Back' went back exactly one level and hid Back (at depth 0 or 0xd)
            if (_phase == 82)
            {
                string stageName = _p3Stage switch { 0 => "items", 1 => "magic", 2 => "target", 3 => "party", _ => "weapon" };
                int wantDepth = _p3Stage == 4 ? 1 : 0;
                bool backed = !t.Open && !view.ReserveOpen && m.BattleDepth == wantDepth && !view.BackTabShown;
                if (backed)
                {
                    Debug.Log($"ffx battle-ux: part3-back ({stageName}) backed out cleanly to depth={m.BattleDepth} (BackShown={view.BackTabShown})");
                    _p3Stage++;
                    Go(80, now);
                    return;
                }
                if (now - _phaseAt > Stall)
                    Finish(false, $"part3-back ({stageName}): clicking Back did not return to depth {wantDepth} (depth={m.BattleDepth}, target={t.Open}, reserve={view.ReserveOpen}, backShown={view.BackTabShown}, clicks={BattleMenuView.BackClicks})");
            }
        }

        // ---- Part 1 / Part 4 uncapped work-not-gap cost benchmark ----

        private static ProfilerRecorder Rec(string name)
        {
            try { return ProfilerRecorder.StartNew(name == "WaitForTargetFPS" ? ProfilerCategory.Internal : ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private IEnumerator RunCostBenchmark(Ui ui)
        {
            var view = ui.Battle;
            var o = view.Outline;
            double phaseSeconds = 8.0;
            if (GameSettings.Arg("battle-ux-cost-seconds") is { } sArg && double.TryParse(sArg, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                phaseSeconds = Math.Clamp(parsed, 2.0, 30.0);

            // Hover a non-current enemy so BOTH DualRing (aimed + hover) AND TargetId + readback run every frame!
            var panel = view.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height);
            yield return new WaitForSecondsRealtime(0.5f);
            int cur = GameHost.Instance?.View.Current?.Menus.BattleTarget.Character ?? -1;
            foreach (var (actor, box) in view.Bodies)
            {
                if (actor == cur) continue;
                var pt = o.TryFindPanelPoint(actor, panel, out var p, out _) ? p : box.center;
                _mouse!.Move(view, pt);
                break;
            }
            yield return new WaitForSecondsRealtime(0.5f);

            int prevVsync = QualitySettings.vSyncCount;
            int prevFps = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var rMain = Rec("CPU Main Thread Frame Time");
            var rWait = Rec("Gfx.WaitForPresentOnGfxThread");
            var rGfxWait = Rec("Gfx.WaitForGfxCommandsFromMainThread");
            var rFps = Rec("WaitForTargetFPS");
            var rRender = Rec("CPU Render Thread Frame Time");
            var rGpu = Rec("GPU Frame Time");

            var phases = new (string Name, bool On)[] { ("off-1", false), ("on", true), ("off-2", false) };
            var sb = new StringBuilder();
            double offWork = 0, onWork = 0, offRender = 0, onRender = 0, offGpu = 0, onGpu = 0;
            int offCount = 0;

            try
            {
                foreach (var (name, on) in phases)
                {
                    BattleTargetOutline.BenchmarkOff = !on;
                    BattleTargetOutline.Measure = true;
                    // 1 s warmup
                    double warmEnd = Time.realtimeSinceStartupAsDouble + 1.0;
                    while (Time.realtimeSinceStartupAsDouble < warmEnd) yield return null;

                    long ticks0 = BattleTargetOutline.Ticks;
                    long drawn0 = o.FramesDrawn;
                    int reads0 = o.IdReads;
                    var work = new List<double>(4096);
                    var raw = new List<double>(4096);
                    var wait = new List<double>(4096);
                    var render = new List<double>(4096);
                    var gpu = new List<double>(4096);
                    var gap = new List<double>(4096);
                    int frames = 0;
                    double endAt = Time.realtimeSinceStartupAsDouble + phaseSeconds;
                    while (Time.realtimeSinceStartupAsDouble < endAt)
                    {
                        yield return null;
                        frames++;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = LastMs(rMain);
                        if (m > 0)
                        {
                            double w = Math.Max(LastMsOr0(rWait), LastMsOr0(rGfxWait)) + LastMsOr0(rFps);
                            raw.Add(m); wait.Add(w); work.Add(Math.Max(0.0, m - w));
                        }
                        double rt = LastMs(rRender);
                        if (rt > 0) render.Add(rt);
                        double g = LastMs(rGpu);
                        if (g > 0) gpu.Add(g);
                    }
                    double ownUs = (BattleTargetOutline.Ticks - ticks0) * 1e6 / Stopwatch.Frequency / Math.Max(1, frames);
                    long drawn = o.FramesDrawn - drawn0;
                    int reads = o.IdReads - reads0;
                    string line = FormattableString.Invariant(
                        $"{name} ({phaseSeconds:F0}s uncapped, {frames} frames, drawn={drawn}, idReads={reads}, own={ownUs:F1} us/f, {Screen.width}x{Screen.height}): mainWork {Stats(work)}, mainRaw {Stats(raw)}, wait {Stats(wait)}, render {Stats(render)}, gpu {Stats(gpu)}, gap {Stats(gap)}");
                    Debug.Log("ffx battle-ux cost: " + line);
                    sb.Append(sb.Length > 0 ? " | " : "").Append(line);
                    if (on) { onWork = Mean(work); onRender = Mean(render); onGpu = Mean(gpu); }
                    else { offWork += Mean(work); offRender += Mean(render); offGpu += Mean(gpu); offCount++; }
                }
            }
            finally
            {
                BattleTargetOutline.BenchmarkOff = false;
                BattleTargetOutline.Measure = false;
                QualitySettings.vSyncCount = prevVsync;
                Application.targetFrameRate = prevFps;
                if (rMain.Valid) rMain.Dispose();
                if (rWait.Valid) rWait.Dispose();
                if (rGfxWait.Valid) rGfxWait.Dispose();
                if (rFps.Valid) rFps.Dispose();
                if (rRender.Valid) rRender.Dispose();
                if (rGpu.Valid) rGpu.Dispose();
            }
            if (offCount > 0) { offWork /= offCount; offRender /= offCount; offGpu /= offCount; }
            string delta = FormattableString.Invariant(
                $"delta (on - off): mainWork {onWork - offWork:+0.000;-0.000;0.000} ms, render {onRender - offRender:+0.000;-0.000;0.000} ms, gpu {onGpu - offGpu:+0.000;-0.000;0.000} ms");
            Debug.Log("ffx battle-ux cost: " + delta);
            Finish(true, $"part1-cost ({LiveLook.Label}): {delta}");
        }

        private static double LastMs(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;
        private static double LastMsOr0(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue >= 0 ? r.LastValue * 1e-6 : 0;
        private static double Mean(List<double> v)
        {
            if (v.Count == 0) return double.NaN;
            double s = 0; foreach (var x in v) s += x; return s / v.Count;
        }
        private static string Stats(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double p95 = v[Math.Min(v.Count - 1, (int)(v.Count * 0.95))];
            double p99 = v[Math.Min(v.Count - 1, (int)(v.Count * 0.99))];
            return FormattableString.Invariant($"mean {Mean(v):F3} / p95 {p95:F3} / p99 {p99:F3} ms (n={v.Count})");
        }

        private void Finish(bool pass, string message)
        {
            _finish = true;
            _clip?.Close();
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({message})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
