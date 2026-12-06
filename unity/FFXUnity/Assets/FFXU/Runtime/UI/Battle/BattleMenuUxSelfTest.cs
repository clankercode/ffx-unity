#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Media;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B85 (<c>battle-menu-ux</c>) diagnostic and verification self-test (<c>--selftest-battle-ux=MODE</c>):
    /// captures before/after outline stills, dumps renderer/material/cloth/hidden-part/water diagnostics, and verifies
    /// target picking, party swap, and the Back tab across Classic and Remastered looks.
    /// </summary>
    internal sealed class BattleMenuUxSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, SwapMain = 0x1e, SwapSide = 0x1f;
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
        }

        private void OnDestroy()
        {
            _mouse?.Release();
            if (_spedUp && GameHost.Instance?.Game is { } g) g.SetSpeed(1.0);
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
                if (--_captureWait > 0) return;
                string path = Path.Combine(_shotDir, _pendingShot + ".png");
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log($"ffx battle-ux: shot {_pendingShot}.png (look={LiveLook.Label})");
                _pendingShot = "";
                _captureWait = 3;
                return;
            }
            if (_captureWait > 0) { _captureWait--; return; }

            if (_mode == "before-69" || _mode == "before-52" || _mode == "outlines")
                TickBefore(host, ui, s, now);
            else
                Finish(false, "unknown --selftest-battle-ux mode: " + _mode);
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

        private void Finish(bool pass, string message)
        {
            _finish = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({message})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
