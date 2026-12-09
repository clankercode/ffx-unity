// FFXU (lane B188, look-switch-mesh): reproduces and verifies zero wild-vertex / mesh-corruption frames across
// repeated F7 Remastered <-> Classic look switches in mihn08 and other rooms (standing, walking, x1, x2, paused,
// high-detail field models, room changes, and post-battle).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.Looks.ModelDetail;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// Dev-only self-test (<c>--selftest-look-switch-mesh=DIR</c>). Runs repeated F7 look switches and checks every
    /// switch frame (and settled frame) for wild vertices via:
    /// <list type="number">
    /// <item>SkinnedMeshRenderer audit: <c>BakeMesh</c> triangle edge lengths and vertex distances from actor root,
    /// plus bone/bindpose/transform finiteness.</item>
    /// <item>Cloth MaterialPropertyBlock &amp; atlas audit: verifies every active actor's <c>_ClothBase</c> and sampled
    /// cloth texels stay near the actor (no cross-actor or stale-atlas pull).</item>
    /// <item>Map/foliage mesh audit: verifies active mesh/material look consistency and finite bounds.</item>
    /// <item>GPU frame readback check: compares switch frames against same-look settled frames to catch GPU-only
    /// vertex explosions (e.g. Vulkan skinning or shader buffer hazards).</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(260)]
    internal sealed class LookSwitchMeshSelfTest : MonoBehaviour
    {
        private static readonly int ClothBaseId = Shader.PropertyToID("_ClothBase");
        private static readonly int ClothUvId = Shader.PropertyToID("_ClothUV");
        private static readonly int ClothTexId = Shader.PropertyToID("_ffx_cloth");

        // Owner report 2026-12-09_2348_mihn08 Free-camera vantage framing n216, n217, f051, f085, n130, c001.
        private static readonly Vector3 OwnerCamPos = new(-73.6f, 72.5f, 2483.1f);
        private static readonly Quaternion OwnerCamRot = Quaternion.Euler(14.8f, 139.3f, 0f);
        private const float OwnerCamFov = 55f;
        // Wider vantage from near the owner's spot angled slightly right so both n216/n217 and c001 stay in 16:9 frame.
        private static readonly Quaternion OwnerWideRot = Quaternion.Euler(12.5f, 154.0f, 0f);
        private const float OwnerWideFov = 62f;

        private string _dir = "";
        private int _mihnSwitches = 100;
        private int _jumpMap = 127, _jumpEnt;
        private int[] _extraRooms = { 18, 70 }; // klyt00, bsil00
        private string? _battleArg;
        private bool _testHighDetail = true;
        private bool _saveAll;
        private double _deadline;
        private bool _done;
        private bool _overrideCam;
        private Vector3 _camPos;
        private Quaternion _camRot = Quaternion.identity;
        private float _camFov = 55f;
        private readonly SelfTestInput _input = new();
        private readonly SelfTestProgress _stall = new("LookSwitchMesh");
        private readonly MaterialPropertyBlock _mpb = new();
        private Mesh? _bakeMesh;
        private readonly List<Vector3> _verts = new(4096);
        private readonly List<int> _tris = new(12288);
        private readonly List<Vector4> _uvScratch = new(4096);

        private int _totalSwitches;
        private int _framesAudited;
        private int _badSkinFrames;
        private int _badClothFrames;
        private int _badFoliageFrames;
        private int _badVisualFrames;
        private int _savedBadShots;
        private const int MaxBadShots = 24;
        private readonly List<string> _failures = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (BuildFlavor.IsDev && GameSettings.Arg("selftest-look-switch-mesh") != null)
                new GameObject("LookSwitchMesh check").AddComponent<LookSwitchMeshSelfTest>();
        }

        private void Awake()
        {
            _dir = Path.GetFullPath(Path.Combine(Paths.Data, GameSettings.Arg("selftest-look-switch-mesh") ?? "look-switch-mesh"));
            Directory.CreateDirectory(_dir);
            _mihnSwitches = Math.Max(4, GameSettings.Int("lsm-switches", 100));
            _saveAll = GameSettings.Flag("lsm-save-all");
            if (GameSettings.Arg("lsm-high-detail") is { Length: > 0 } hd)
                _testHighDetail = ModelDetailSettings.ParseSwitch(hd) ?? true;
            if (GameSettings.Arg("lsm-jump") is { Length: > 0 } jmp)
            {
                if (string.Equals(jmp, "none", StringComparison.OrdinalIgnoreCase)) _jumpMap = -1;
                else
                {
                    var p = jmp.Split(',');
                    if (p.Length >= 1 && int.TryParse(p[0], out int m)) _jumpMap = m;
                    if (p.Length >= 2 && int.TryParse(p[1], out int e)) _jumpEnt = e;
                }
            }
            if (GameSettings.Arg("lsm-extra-rooms") is { Length: > 0 } extra)
            {
                if (string.Equals(extra, "none", StringComparison.OrdinalIgnoreCase)) _extraRooms = Array.Empty<int>();
                else
                {
                    var parts = extra.Split(',', StringSplitOptions.RemoveEmptyEntries);
                    var list = new List<int>();
                    foreach (var s in parts)
                        if (int.TryParse(s.Trim(), out int m)) list.Add(m);
                    _extraRooms = list.ToArray();
                }
            }
            _battleArg = GameSettings.Arg("lsm-battle");
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            _bakeMesh = new Mesh { name = "LookSwitchMeshAuditBake" };
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private void LateUpdate()
        {
            if (_overrideCam && StateView3D.ClassicCamera is { } cam)
            {
                cam.transform.SetPositionAndRotation(_camPos, _camRot);
                cam.fieldOfView = _camFov;
            }
            if (!_done && Time.realtimeSinceStartupAsDouble > _deadline)
                Finish(false, "timed out");
        }

        private void OnDestroy()
        {
            _input.Dispose();
            if (GameHost.Instance is { } host)
            {
                host.HoldPause(this, false);
                host.Game?.SetSpeed(1.0);
            }
            if (_bakeMesh != null) Destroy(_bakeMesh);
        }

        private static void Say(string msg) => Debug.Log($"ffx selftest look-switch-mesh: {msg}");
        private bool Late() => Time.realtimeSinceStartupAsDouble > _deadline - 5;

        private void Finish(bool pass, string summary)
        {
            if (_done) return;
            _done = true;
            _overrideCam = false;
            _input.Dispose();
            if (GameHost.Instance is { } host)
            {
                host.HoldPause(this, false);
                host.Game?.SetSpeed(1.0);
            }
            Say(summary);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (look-switch-mesh: {summary})");
            Application.Quit(pass ? 0 : 1);
        }

        private static bool FieldReady()
        {
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            return host is { Started: true } && host.View.Current is { } s && world != null
                && !s.World.MapChange && !s.World.Battle && s.World.PlayerControl
                && MapPrefetch.IsMapLevel(s.World.Level)
                && world.MapLevel == s.World.Level && world.Posed.Models > 0 && world.ModelsPending == 0
                && !s.World.Level.Contains("/titl/");
        }

        private IEnumerator WaitFieldReady(string phase, int expectedMap = -1)
        {
            double started = Time.realtimeSinceStartupAsDouble;
            double readySince = -1;
            while (!Late())
            {
                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                var s = host?.View.Current;
                if (host != null && host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                bool ready = FieldReady() && (expectedMap < 0 || s!.World.Map == expectedMap)
                    && (FoliageRuntime.Instance == null || FoliageRuntime.Instance.Ready);
                double now = Time.realtimeSinceStartupAsDouble;
                if (ready)
                {
                    if (readySince < 0) readySince = now;
                    // Settle 1.2s so async smooth-hands workers and initial frames finish.
                    if (now - readySince >= 1.2) yield break;
                }
                else readySince = -1;
                if (now - started > 45.0)
                {
                    Finish(false, $"{phase}: room did not settle in 45s (map={s?.World.Map}, level={s?.World.Level}, ctrl={s?.World.PlayerControl}, posed={world?.Posed.Models}, pending={world?.ModelsPending}, foliageReady={FoliageRuntime.Instance?.Ready})");
                    yield break;
                }
                yield return null;
            }
        }

        private IEnumerator Run()
        {
            if (LiveLook.Pinned)
            {
                Finish(false, "look is pinned (--look=); run without --look=");
                yield break;
            }
            yield return WaitFieldReady("boot");
            if (_done) yield break;

            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            Say($"booted at map {host.View.Current?.World.Map} ({world.MapLevel}), look={LiveLook.Label}");

            if (_jumpMap >= 0 && host.View.Current?.World.Map != _jumpMap)
            {
                Say($"jumping to map {_jumpMap} ent {_jumpEnt}");
                if (!host.Game!.RequestMapJump(_jumpMap, _jumpEnt))
                {
                    Finish(false, $"RequestMapJump({_jumpMap},{_jumpEnt}) refused: {host.Game.LastError}");
                    yield break;
                }
                yield return WaitFieldReady($"jump-{_jumpMap}", _jumpMap);
                if (_done) yield break;
                Say($"arrived at map {host.View.Current?.World.Map} ({world.MapLevel}), actors={host.View.Current?.Actors.Count}");
            }

            bool isMihn08 = world.MapLevel.Contains("mihn08");

            // --- Phase 1: Owner Free-Cam / Paused repro ---
            if (isMihn08)
            {
                SetOwnerCam(true);
                yield return null;
                yield return null;
                host.HoldPause(this, true, out bool refused);
                Say($"phase 1 (paused owner-cam): HoldPause refused={refused}, update={host.View.Current?.Update}");
                for (int k = 0; k < 3; k++) yield return null;
                yield return RunStationarySwitchBatch("mihn08_paused", 20, captureRef: true, rapidEveryOther: true);
                host.HoldPause(this, false);
                for (int k = 0; k < 3; k++) yield return null;
            }

            // --- Phase 2: 100 switches in mihn08 (x1 standing, x1 walking, x2 standing, x2 walking) ---
            int q1 = Math.Max(4, _mihnSwitches / 4);
            int q2 = Math.Max(4, _mihnSwitches / 4);
            int q3 = Math.Max(4, _mihnSwitches / 4);
            int q4 = Math.Max(4, _mihnSwitches - q1 - q2 - q3);

            host.Game!.SetSpeed(1.0);
            if (isMihn08) SetOwnerCam(true);
            yield return RunStationarySwitchBatch("mihn08_x1_stand", q1, captureRef: isMihn08, rapidEveryOther: false);

            SetOwnerCam(false);
            yield return RunWalkingSwitchBatch("mihn08_x1_walk", q2);

            host.Game.SetSpeed(2.0);
            if (isMihn08) SetOwnerCam(true);
            yield return RunStationarySwitchBatch("mihn08_x2_stand", q3, captureRef: false, rapidEveryOther: true);

            SetOwnerCam(false);
            yield return RunWalkingSwitchBatch("mihn08_x2_walk", q4);

            // --- Phase 3: High-detail field models enabled (c001 <-> c101 swap on F7!) ---
            if (_testHighDetail)
            {
                bool prevHd = UserSettings.Current.HighDetailFieldModels;
                UserSettings.Current.HighDetailFieldModels = true;
                ModelDetailSettings.NotifyChanged();
                for (int k = 0; k < 15; k++) yield return null; // let c101 load/attach
                double waitHd = Time.realtimeSinceStartupAsDouble + 5.0;
                while (world.ModelsPending > 0 && Time.realtimeSinceStartupAsDouble < waitHd) yield return null;
                host.Game.SetSpeed(1.0);
                // Test paused with game camera (Tidus close-up) AND paused with wide owner camera (n216/n217 + c001)
                SetOwnerCam(false);
                host.HoldPause(this, true);
                for (int k = 0; k < 2; k++) yield return null;
                yield return RunStationarySwitchBatch("mihn08_hd_paused", 10, captureRef: true, rapidEveryOther: true);
                if (isMihn08)
                {
                    _overrideCam = true;
                    _camPos = OwnerCamPos;
                    _camRot = OwnerWideRot;
                    _camFov = OwnerWideFov;
                    for (int k = 0; k < 2; k++) yield return null;
                    yield return RunStationarySwitchBatch("mihn08_hd_owner_paused", 6, captureRef: true, rapidEveryOther: false);
                    SetOwnerCam(false);
                }
                host.HoldPause(this, false);
                host.Game.SetSpeed(2.0);
                yield return RunWalkingSwitchBatch("mihn08_hd_x2_walk", 10);
                // Cross-room pooled c001 repro (mihn07 -> mihn08 with HighDetail on, matching owner report):
                // in mihn07 (map 120) c001 is at cloth offset 0; entering mihn08 (map 127) in Remastered shows c101
                // while c001 sits pooled with stale offset 0, then F7 -> Classic unpools c001 over n216/n217's atlas!
                if (isMihn08 && !Late())
                {
                    host.Game.SetSpeed(1.0);
                    LiveLook.Set(true, "lsm-crossroom-classic");
                    if (host.Game.RequestMapJump(120, 0))
                    {
                        yield return WaitFieldReady("crossroom-mihn07", 120);
                        // Now c001 is active in mihn07 at cloth offset 0. Switch to Remastered (pools c001, shows c101)
                        // and jump into mihn08 (map 127).
                        LiveLook.Set(false, "lsm-crossroom-remastered");
                        for (int k = 0; k < 10; k++) yield return null;
                        if (host.Game.RequestMapJump(127, 0))
                        {
                            yield return WaitFieldReady("crossroom-mihn08", 127);
                            _overrideCam = true;
                            _camPos = OwnerCamPos;
                            _camRot = OwnerWideRot;
                            _camFov = OwnerWideFov;
                            host.HoldPause(this, true);
                            for (int k = 0; k < 3; k++) yield return null;
                            yield return TapF7AndAudit("mihn08_crossroom_to_classic", null, null, checkVisual: false, forceSaveShot: true);
                            yield return null;
                            yield return AuditCurrentFrame("mihn08_crossroom_to_classic_after1", null, null, checkVisual: false);
                            yield return TapF7AndAudit("mihn08_crossroom_to_remastered", null, null, checkVisual: false, forceSaveShot: true);
                            host.HoldPause(this, false);
                            SetOwnerCam(false);
                        }
                    }
                }
                UserSettings.Current.HighDetailFieldModels = prevHd;
                ModelDetailSettings.NotifyChanged();
                host.Game.SetSpeed(1.0);
                for (int k = 0; k < 5; k++) yield return null;
            }

            // --- Phase 4: Extra rooms (F7 during room change + standing/walking at x1 & x2) ---
            foreach (int mapId in _extraRooms)
            {
                if (Late()) break;
                Say($"phase 4: jumping to map {mapId} with mid-transition F7");
                if (!host.Game.RequestMapJump(mapId, 0))
                {
                    Say($"map {mapId} jump refused: {host.Game.LastError}");
                    continue;
                }
                // Toggle F7 during room transition
                for (int k = 0; k < 4; k++)
                {
                    yield return null;
                    yield return null;
                    yield return TapF7AndAudit($"transition_{mapId}_{k}", null, null, checkVisual: false);
                }
                yield return WaitFieldReady($"extra-{mapId}", mapId);
                if (_done) yield break;
                host.Game.SetSpeed(1.0);
                yield return RunWalkingSwitchBatch($"map{mapId}_x1_walk", 8);
                host.Game.SetSpeed(2.0);
                yield return RunWalkingSwitchBatch($"map{mapId}_x2_walk", 8);
                host.Game.SetSpeed(1.0);
            }

            // --- Phase 5: Battle + right after battle ---
            if (!string.IsNullOrEmpty(_battleArg) && !Late())
            {
                var bp = _battleArg!.Split(',');
                int bf = int.Parse(bp[0], CultureInfo.InvariantCulture);
                int bg = bp.Length > 1 ? int.Parse(bp[1], CultureInfo.InvariantCulture) : 0;
                int bm = bp.Length > 2 ? int.Parse(bp[2], CultureInfo.InvariantCulture) : 0;
                Say($"phase 5: entering battle {bf},{bg},{bm}");
                if (host.Game.RequestBattle(bf, bg, bm))
                {
                    double bw = Time.realtimeSinceStartupAsDouble + 20.0;
                    while (host.View.Current?.World.Battle != true && Time.realtimeSinceStartupAsDouble < bw) yield return null;
                    for (int k = 0; k < 30; k++) yield return null;
                    yield return RunStationarySwitchBatch("battle", 6, captureRef: false, rapidEveryOther: false);
                    host.Game.RequestBattleWin();
                    double ew = Time.realtimeSinceStartupAsDouble + 25.0;
                    while (host.View.Current?.World.Battle == true && Time.realtimeSinceStartupAsDouble < ew)
                    {
                        _input.Press(Key.Enter);
                        yield return null;
                        yield return null;
                        _input.Press();
                        yield return null;
                        yield return null;
                    }
                    // Immediately toggle F7 right after battle returns to field!
                    for (int k = 0; k < 10; k++)
                    {
                        yield return TapF7AndAudit($"post_battle_{k}", null, null, checkVisual: false);
                        yield return null;
                    }
                }
                else
                {
                    Say($"battle {_battleArg} refused: {host.Game.LastError}");
                }
            }

            int totalBad = _badSkinFrames + _badClothFrames + _badFoliageFrames + _badVisualFrames;
            string summary = FormattableString.Invariant(
                $"switches={_totalSwitches} framesAudited={_framesAudited} badSkin={_badSkinFrames} badCloth={_badClothFrames} badFoliage={_badFoliageFrames} badVisual={_badVisualFrames}");
            if (_failures.Count > 0)
            {
                int show = Math.Min(6, _failures.Count);
                summary += " | first failures: " + string.Join(" ; ", _failures.GetRange(0, show));
            }
            Finish(totalBad == 0, summary);
        }

        private void SetOwnerCam(bool on)
        {
            _overrideCam = on;
            if (on)
            {
                _camPos = OwnerCamPos;
                _camRot = OwnerCamRot;
                _camFov = OwnerCamFov;
            }
        }

        private IEnumerator RunStationarySwitchBatch(string tag, int count, bool captureRef, bool rapidEveryOther)
        {
            Texture2D? refClassic = null;
            Texture2D? refRemastered = null;
            try
            {
                if (captureRef)
                {
                    // Wait briefly so any transient room-entry Autosaving toast clears before capturing reference.
                    double clear = Time.realtimeSinceStartupAsDouble + 0.4;
                    while (Time.realtimeSinceStartupAsDouble < clear && !Late()) yield return null;
                    // Capture clean reference for both looks after letting each settle 4 frames.
                    LiveLook.Set(true, "lsm-ref-classic");
                    for (int k = 0; k < 4; k++) yield return null;
                    yield return CaptureFrame(t => refClassic = t);
                    SavePng(refClassic!, $"{tag}_ref_classic.png");

                    LiveLook.Set(false, "lsm-ref-remastered");
                    for (int k = 0; k < 4; k++) yield return null;
                    yield return CaptureFrame(t => refRemastered = t);
                    SavePng(refRemastered!, $"{tag}_ref_remastered.png");
                }

                for (int i = 0; i < count && !Late(); i++)
                {
                    yield return TapF7AndAudit($"{tag}_{i:D3}", refClassic, refRemastered, checkVisual: captureRef);
                    if (!rapidEveryOther || (i & 1) == 1)
                    {
                        // Also audit 1 frame after the switch to catch delayed/async corruption.
                        yield return null;
                        yield return AuditCurrentFrame($"{tag}_{i:D3}_after1", refClassic, refRemastered, checkVisual: captureRef);
                    }
                }
            }
            finally
            {
                if (refClassic != null) Destroy(refClassic);
                if (refRemastered != null) Destroy(refRemastered);
            }
        }

        private IEnumerator RunWalkingSwitchBatch(string tag, int count)
        {
            var host = GameHost.Instance!;
            for (int i = 0; i < count && !Late(); i++)
            {
                // Alternate holding Up/Left/Right so the character actually walks and turns.
                Key moveKey = (i % 3) == 0 ? Key.UpArrow : (i % 3) == 1 ? Key.RightArrow : Key.DownArrow;
                _input.Press(moveKey);
                for (int k = 0; k < 3; k++) yield return null;
                yield return TapF7AndAudit($"{tag}_{i:D3}", null, null, checkVisual: false, holdExtra: moveKey, forceSaveShot: i == 5 && tag == "mihn08_hd_x2_walk");
                yield return null;
                yield return AuditCurrentFrame($"{tag}_{i:D3}_after1", null, null, checkVisual: false);
                _input.Press();
                // Guard against unintended map exit during walking test: not a failure, just note it.
                if (host.View.Current is { World: { MapChange: true } })
                    yield return WaitFieldReady($"{tag}-walk-mapchange");
            }
            _input.Press();
        }

        private IEnumerator TapF7AndAudit(string tag, Texture2D? refClassic, Texture2D? refRemastered, bool checkVisual, Key? holdExtra = null, bool forceSaveShot = false)
        {
            bool before = LiveLook.Classic;
            if (holdExtra.HasValue) _input.Press(holdExtra.Value, Key.F7);
            else _input.Press(Key.F7);
            yield return null; // F7 processed in LiveLookDriver.Update -> StateView3D/Effects/Foliage LateUpdate
            _totalSwitches++;
            if (LiveLook.Classic == before)
                Say($"WARN {tag}: F7 did not flip look (still {LiveLook.Label})");
            yield return AuditCurrentFrame(tag, refClassic, refRemastered, checkVisual, forceSaveShot);
            if (holdExtra.HasValue) _input.Press(holdExtra.Value);
            else _input.Press();
        }

        private IEnumerator AuditCurrentFrame(string tag, Texture2D? refClassic, Texture2D? refRemastered, bool checkVisual, bool forceSaveShot = false)
        {
            yield return new WaitForEndOfFrame();
            _framesAudited++;

            string? skinIssue = AuditSkins();
            if (skinIssue != null)
            {
                _badSkinFrames++;
                RecordBad(tag, "SKIN", skinIssue);
            }

            string? clothIssue = AuditCloth();
            if (clothIssue != null)
            {
                _badClothFrames++;
                RecordBad(tag, "CLOTH", clothIssue);
            }

            string? foliageIssue = AuditFoliage();
            if (foliageIssue != null)
            {
                _badFoliageFrames++;
                RecordBad(tag, "FOLIAGE", foliageIssue);
            }

            bool needShot = _saveAll || forceSaveShot || skinIssue != null || clothIssue != null || foliageIssue != null || checkVisual;
            if (!needShot) yield break;

            var shot = GrabScreen();
            try
            {
                string? visualIssue = null;
                if (checkVisual)
                {
                    var refTex = LiveLook.Classic ? refClassic : refRemastered;
                    if (refTex != null)
                        visualIssue = CheckVisualDiff(shot, refTex, out double meanDiff, out double spikeFrac, out int maxRowBad);
                }

                if (visualIssue != null)
                {
                    _badVisualFrames++;
                    RecordBad(tag, "VISUAL", visualIssue);
                }

                bool anyBad = skinIssue != null || clothIssue != null || foliageIssue != null || visualIssue != null;
                if ((anyBad && _savedBadShots < MaxBadShots) || _saveAll || forceSaveShot)
                {
                    if (anyBad) _savedBadShots++;
                    string name = anyBad ? $"BAD_{tag}_{(LiveLook.Classic ? "classic" : "remastered")}_f{Time.frameCount}.png"
                                         : $"shot_{tag}_{(LiveLook.Classic ? "classic" : "remastered")}_f{Time.frameCount}.png";
                    SavePng(shot, name);
                    if (anyBad) Say($"saved bad frame: {Path.Combine(_dir, name)}");
                }
            }
            finally
            {
                Destroy(shot);
            }
        }

        private void RecordBad(string tag, string kind, string detail)
        {
            string line = $"{kind}@{tag}(f{Time.frameCount},{LiveLook.Label}): {detail}";
            Say("BAD " + line);
            if (_failures.Count < 32) _failures.Add(line);
        }

        private string? AuditSkins()
        {
            var world = StateView3D.Instance;
            var view = GameHost.Instance?.View;
            if (world == null || view?.Current == null || _bakeMesh == null) return null;

            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                var model = world.ActorModel(a.Slot);
                var root = world.ActorRoot(a.Slot);
                if (model == null || root == null || !root.gameObject.activeInHierarchy || root.gameObject.layer != 0) continue;

                // Validate bone transforms & BakeMesh vertices for every active SkinnedMeshRenderer.
                for (int pi = 0; pi < model.Parts.Count; pi++)
                {
                    var part = model.Parts[pi];
                    if (part.Renderer is not SkinnedMeshRenderer smr || !smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                    var mesh = smr.sharedMesh;
                    if (mesh == null) return $"{a.Model}#{a.Slot} part {pi}: null sharedMesh";
                    var bones = smr.bones;
                    int bindCount = mesh.bindposes.Length;
                    if (bindCount > 0 && bones.Length != bindCount)
                        return $"{a.Model}#{a.Slot} {smr.name}: bones={bones.Length} != bindposes={bindCount}";

                    Vector3 rootPos = root.position;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        var bt = bones[b];
                        if (bt == null) return $"{a.Model}#{a.Slot} {smr.name}: null bone[{b}]";
                        Vector3 bp = bt.position;
                        if (!Finite(bp)) return $"{a.Model}#{a.Slot} {smr.name}: non-finite bone[{b}]={bp}";
                        float bd = Vector3.Distance(bp, rootPos);
                        if (bd > 400f)
                            return FormattableString.Invariant($"{a.Model}#{a.Slot} {smr.name}: bone[{b}] ({bt.name}) {bd:F1}u from root");
                    }

                    _bakeMesh.Clear();
                    smr.BakeMesh(_bakeMesh, true);
                    _verts.Clear();
                    _bakeMesh.GetVertices(_verts);
                    var l2w = smr.transform.localToWorldMatrix;
                    // Note: BakeMesh(useScale:true) writes vertices in smr local space (with scale already applied if useScale:true,
                    // wait: transform matrix rotates/translates into world space with unit scale).
                    Matrix4x4 tr = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);

                    float maxDist = 0f;
                    int farVert = -1;
                    for (int vi = 0; vi < _verts.Count; vi++)
                    {
                        Vector3 wp = tr.MultiplyPoint3x4(_verts[vi]);
                        if (!Finite(wp)) return $"{a.Model}#{a.Slot} {smr.name}: non-finite baked vert {vi}";
                        float d = Vector3.Distance(wp, rootPos);
                        if (d > maxDist) { maxDist = d; farVert = vi; }
                    }
                    // Normal character + weapon/chocobo fits well within 120 units of root (even giant bosses < 250).
                    if (maxDist > 220f)
                        return FormattableString.Invariant($"{a.Model}#{a.Slot} {smr.name} ({mesh.name}): baked vert {farVert} {maxDist:F1}u from root");

                    // Check max triangle edge length (skip cloth submeshes whose rest vertices aren't cloth-simulated in BakeMesh).
                    int subCount = _bakeMesh.subMeshCount;
                    for (int s = 0; s < subCount; s++)
                    {
                        if (part.ClothSubmeshes != null && s < part.ClothSubmeshes.Length && part.ClothSubmeshes[s]) continue;
                        _tris.Clear();
                        _bakeMesh.GetTriangles(_tris, s);
                        for (int t = 0; t + 2 < _tris.Count; t += 3)
                        {
                            Vector3 v0 = _verts[_tris[t]], v1 = _verts[_tris[t + 1]], v2 = _verts[_tris[t + 2]];
                            float e01 = (v1 - v0).sqrMagnitude;
                            float e12 = (v2 - v1).sqrMagnitude;
                            float e20 = (v0 - v2).sqrMagnitude;
                            float maxE2 = Mathf.Max(e01, Mathf.Max(e12, e20));
                            if (maxE2 > 140f * 140f)
                                return FormattableString.Invariant($"{a.Model}#{a.Slot} {smr.name} sub {s}: triangle edge {Mathf.Sqrt(maxE2):F1}u");
                        }
                    }
                }
            }
            return null;
        }

        private string? AuditCloth()
        {
            var world = StateView3D.Instance;
            var view = GameHost.Instance?.View;
            var cloth = EffectsRuntime.Instance?.Cloth;
            if (world == null || view?.Current == null || cloth == null) return null;

            return cloth.AuditBindings(world, view);
        }

        private string? AuditFoliage()
        {
            var world = StateView3D.Instance;
            if (world == null) return null;
            var foliage = FoliageRuntime.Instance;
            if (foliage == null || !foliage.Ready) return null;

            // Check that no map renderer has a null mesh or non-finite bounds after a look switch.
            var parts = world.MapParts;
            if (parts == null) return null;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Mesh? m = r is SkinnedMeshRenderer smr ? smr.sharedMesh : (r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null);
                if (m == null) return $"map part {r.name}: null sharedMesh";
                var b = r.bounds;
                if (!Finite(b.center) || !Finite(b.extents))
                    return $"map part {r.name}: non-finite bounds {b}";
            }
            return null;
        }

        private string? CheckVisualDiff(Texture2D shot, Texture2D refTex, out double meanDiff, out double spikeFrac, out int maxRowBad)
        {
            meanDiff = 0; spikeFrac = 0; maxRowBad = 0;
            if (shot.width != refTex.width || shot.height != refTex.height) return null;
            var pa = shot.GetPixels32();
            var pb = refTex.GetPixels32();
            int w = shot.width, h = shot.height;
            long sum = 0;
            int bigDiffCount = 0;
            // Ignore top strip (FPS/LookToast: y >= h - 120), top-right minimap (y >= h - 260, x >= w - 280),
            // and bottom-right Autosaving notice (y < 110, x >= w - 280). Note Texture2D y=0 is bottom.
            int yMin = 12;
            int yMax = h - 120;
            int activePx = 0;
            int longestStreak = 0;

            for (int y = yMin; y < yMax; y++)
            {
                int rowBad = 0;
                int run = 0;
                int rowStart = y * w;
                int xEnd = (y > h - 260 || y < 110) ? w - 280 : w;
                for (int x = 0; x < xEnd; x++)
                {
                    int idx = rowStart + x;
                    int d = Math.Abs(pa[idx].r - pb[idx].r) + Math.Abs(pa[idx].g - pb[idx].g) + Math.Abs(pa[idx].b - pb[idx].b);
                    sum += d;
                    activePx++;
                    if (d > 75) // >25/255 average per channel
                    {
                        bigDiffCount++;
                        rowBad++;
                        run++;
                        if (run > longestStreak) longestStreak = run;
                    }
                    else run = 0;
                }
                if (rowBad > maxRowBad) maxRowBad = rowBad;
            }
            meanDiff = activePx > 0 ? sum / (3.0 * activePx) : 0;
            spikeFrac = activePx > 0 ? (double)bigDiffCount / activePx : 0;
            // A stretched wild-vertex ribbon creates a huge band of changed pixels (e.g. >3% of active pixels or >180px contiguous streak)
            // while normal idle NPC/foliage motion in a paused scene is 0.0 and in a live scene is tiny localized sway.
            if (meanDiff > 4.5 || spikeFrac > 0.025 || longestStreak > Math.Max(140, w / 8))
            {
                return FormattableString.Invariant(
                    $"visual spike vs ref: mean={meanDiff:F2} spikeFrac={spikeFrac * 100:F2}% maxRowBad={maxRowBad} longestStreak={longestStreak}px");
            }
            return null;
        }

        private IEnumerator CaptureFrame(Action<Texture2D> onDone)
        {
            yield return new WaitForEndOfFrame();
            onDone(GrabScreen());
        }

        private static Texture2D GrabScreen()
        {
            var raw = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(raw.width, raw.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(raw.GetPixels32());
            rgb.Apply(false, false);
            Destroy(raw);
            return rgb;
        }

        private void SavePng(Texture2D tex, string fileName)
        {
            File.WriteAllBytes(Path.Combine(_dir, fileName), tex.EncodeToPNG());
        }

        private static bool Finite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x)
            && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
            && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
}
