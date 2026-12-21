// FFXU (lane B149, room-shadows): diagnostic walk, multi-mode comparison pictures, 78-room shadow-rule census, and cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.AmbientOcclusion;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Rooms3D
{
    /// <summary>
    /// Lane B149 self-test (<c>--selftest-room-shadows</c>):
    /// <list type="bullet">
    /// <item><c>--room-shadow-walk-kami01</c>: on devsave 52 (<c>kami01</c>), captures spawn, walks to the counter,
    /// right side, and open back door threshold (enforcing the 5 s stall rule), taking mode-matrix stills at key spots.</item>
    /// <item><c>--room-shadow-rooms=263,159,...</c>: warps to each map and captures the mode matrix (Shadows High/Low/Off,
    /// blob on/off, SSAO on/off, Classic) plus full shadow/layer/floor diagnostics.</item>
    /// <item><c>--room-shadow-census=all</c> (or CSV of maps): verifies the rebuilt-room shadow invariants across every
    /// listed room (PASS/FAIL).</item>
    /// <item><c>--room-shadow-cost=S</c>: uncapped frame-work cost in <c>kami01</c> (main work minus waits, render, GPU, gap).</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class RoomShadowSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5.0;
        private const double GlobalStallSeconds = 30.0;

        private string _dir = "";
        private string _tag = "run";
        private string _where = "starting";
        private double _progress;
        private bool _finish;
        private readonly List<string> _censusRows = new List<string>();
        private readonly List<string> _failures = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-room-shadows"))
                new GameObject("FFXU room-shadows self-test").AddComponent<RoomShadowSelfTest>();
        }

        private void Start()
        {
            string dir = GameSettings.Arg("room-shadow-out") ?? "room-shadows";
            _dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
            Directory.CreateDirectory(_dir);
            _tag = GameSettings.Arg("room-shadow-tag") ?? "run";
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy()
        {
            GameInput.SyntheticStick = Vector2.zero;
            RestoreDefaults();
        }

        private void RestoreDefaults()
        {
            GroundShadowView.ForceDisabled = false;
            AmbientOcclusionRuntime.SetOverride(null);
            if (!LiveLook.Pinned) LiveLook.Set(false, "room-shadow-restore");
            UI.OptionsPanel.ApplyShadowsForRun(UserSettings.Effective().Shadows);
            GameHost.Instance?.HoldPause(this, false);
        }

        private static void Log(string line) => Debug.Log("ffx room-shadow: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 120;
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > GlobalStallSeconds)
                {
                    Finish(false, $"stuck {GlobalStallSeconds:F0} s at: {_where}");
                    yield break;
                }
                yield return null;
            }
        }

        private static GameHost Host => GameHost.Instance!;

        private IEnumerator Frames(int count, string where)
        {
            for (int i = 0; i < count; i++) { Progress(where); yield return null; }
        }

        private static List<int> Ints(string? csv)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(csv)) return list;
            foreach (var part in csv!.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) list.Add(v);
            return list;
        }

        // All 78 rebuilt rooms from docs/rooms-3d-census.md (one map number per rebuilt level).
        private static readonly int[] AllRebuiltRoomMaps =
        {
            276, 303, 286, 275, // azit00, azit05, azit06, azit07
            142, 143, 144, 145, 146, 147, // bsvr04, bsvr05, bsvr06, bsvr09, bsyt03, bsyt04
            305, 180, 181, 182, 287, // bvyt01, bvyt02, bvyt03, bvyt04, bvyt06
            210, 160, 161, // djyt02, djyt04, djyt05
            234, 187, 188, 235, 189, 190, 236, // genk02, genk04, genk05, genk06, genk11, genk12, genk13
            243, 172, 173, 174, // guad01, guad02, guad03, guad04
            211, 351, 265, 375, // hiku00, hiku02, hiku05, hiku20
            175, 257, // ikai00, ikai01
            263, 264, 256, // kami01, kami02, kami04
            166, 155, 156, // klyt02, klyt06, klyt07
            157, 170, 158, 184, // lchb09, lchb10, lchb11, lchb12
            159, 377, // luca04, luca08
            215, // maca01
            176, 273, 177, 274, 238, 183, // mcfr05, mcfr06, mcfr07, mcfr08, mcfr09, mcfr11
            178, 179, // mcyt03, mcyt04
            171, // mihn03
            309, // mtgz03
            307, // nagi07
            151, 152, 293, 294, // ptkl08, ptkl14, ptkl17, ptkl18
            322, // sins00
            154, 148, 149, 150, // slik03, slik04, slik07, slik08
            185, 237, 167, 168, 169, // swin03, swin04, swin07, swin08, swin09
            314, 315, // zkrn03, zkrn06
            297, 370, 371, // znkd00, znkd12, znkd13
        };

        private IEnumerator Run()
        {
            double bootEnd = Time.realtimeSinceStartupAsDouble + 120;
            while (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null)
            {
                if (Time.realtimeSinceStartupAsDouble > bootEnd) { Finish(false, "game did not start"); yield break; }
                Progress("boot");
                yield return null;
            }

            int baseSave = GameSettings.Int("devsave", 52);
            yield return WaitSettled(20, "initial devsave");

            // 1. kami01 walk & spots
            if (GameSettings.Flag("room-shadow-walk-kami01"))
            {
                yield return RunKami01Walk(baseSave);
            }

            // 2. Multi-room mode matrix pictures & diagnostics
            var rooms = Ints(GameSettings.Arg("room-shadow-rooms"));
            if (rooms.Count > 0)
            {
                int warpBase = GameSettings.Int("room-shadow-base-save", 7);
                for (int i = 0; i < rooms.Count; i++)
                {
                    int map = rooms[i];
                    if (Host.View.Current?.World.Map != map)
                    {
                        yield return LoadDevSave(warpBase);
                        if (Host.View.Current?.World.Map != map)
                        {
                            if (!Host.Game!.RequestMapJump(map, 0)) { _failures.Add($"warp {map}: {Host.Game.LastError}"); continue; }
                            yield return WaitMap(map, 20);
                        }
                    }
                    yield return CaptureRoomMatrix($"map{map:000}");
                }
            }

            // 3. Census mode
            string? censusArg = GameSettings.Arg("room-shadow-census");
            if (!string.IsNullOrEmpty(censusArg))
            {
                var cmaps = string.Equals(censusArg.Trim(), "all", StringComparison.OrdinalIgnoreCase)
                    ? new List<int>(AllRebuiltRoomMaps)
                    : Ints(censusArg);
                yield return RunCensus(cmaps);
            }

            // 4. Cost mode
            int costSec = GameSettings.Int("room-shadow-cost", 0);
            if (costSec > 0)
            {
                if (Host.View.Current?.World.Map != 263)
                    yield return LoadDevSave(52);
                yield return MeasureCost(costSec);
            }

            Finish(_failures.Count == 0, _failures.Count == 0 ? "done" : string.Join("; ", _failures));
        }

        private IEnumerator RunKami01Walk(int save)
        {
            if (Host.View.Current?.World.Map != 263)
                yield return LoadDevSave(save);

            // Spot 0: spawn (full matrix)
            LogDiagnostics("kami01-spawn");
            yield return CaptureRoomMatrix("kami01-spawn");

            // Walk around save sphere down-right, then in front of the counter (x ~ 2, z ~ -34)
            yield return WalkTo(new Vector3(-22f, 0f, -34f), 4.0f, "kami01-midleft");
            yield return WalkTo(new Vector3(2f, 0f, -34f), 4.0f, "kami01-counter");
            LogDiagnostics("kami01-counter");
            yield return CaptureRoomMatrix("kami01-counter", shortMatrix: false);

            // Spot 2: near right side / Lulu / Wakka / stool (x ~ 22, z ~ -34)
            yield return WalkTo(new Vector3(22f, 0f, -34f), 4.5f, "kami01-right");
            LogDiagnostics("kami01-right");
            yield return CaptureRoomMatrix("kami01-right", shortMatrix: true);

            // Spot 3: up to the open back door threshold (x ~ 28, z ~ -12)
            yield return WalkTo(new Vector3(28f, 0f, -12f), 4.5f, "kami01-door");
            LogDiagnostics("kami01-door");
            yield return CaptureRoomMatrix("kami01-door", shortMatrix: false);
        }

        private bool TryPlayerPos(out Vector3 pos)
        {
            pos = Vector3.zero;
            var world = StateView3D.Instance;
            if (world == null) return false;
            var actors = Host.View.Actors();
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a.Shown && a.Actor.Player)
                {
                    var r = world.ActorRoot(a.Actor.Slot);
                    if (r != null) { pos = r.position; return true; }
                }
            }
            return false;
        }

        private IEnumerator WalkTo(Vector3 target, float arriveRadius, string label)
        {
            string? held = null; // lane B588: not while a room hold stops the game; the cap fails the run
            yield return WarpWait.UntilGameRunning(Host, why => held = why);
            if (held != null) { _failures.Add($"walk {label}: {held}"); Log($"walk {label}: FAIL {held}"); yield break; }
            double start = Time.realtimeSinceStartupAsDouble;
            double lastMovedAt = start;
            Vector3 lastPos = Vector3.zero;
            TryPlayerPos(out lastPos);
            Log($"walk {label}: from ({lastPos.x:F1},{lastPos.z:F1}) toward ({target.x:F1},{target.z:F1})");
            try
            {
                while (Time.realtimeSinceStartupAsDouble - start < 14.0)
                {
                    Progress($"walk {label}");
                    var s = Host.View.Current;
                    if (s == null || s.World.Map != 263 || !s.World.PlayerControl)
                    {
                        Log($"walk {label}: lost map/control (map={s?.World.Map}, ctrl={s?.World.PlayerControl})");
                        break;
                    }
                    if (!TryPlayerPos(out var cur)) { yield return null; continue; }
                    Vector2 delta = new Vector2(target.x - cur.x, target.z - cur.z);
                    float dist = delta.magnitude;
                    if (dist <= arriveRadius)
                    {
                        Log($"walk {label}: arrived at ({cur.x:F1},{cur.z:F1}) dist={dist:F1}");
                        break;
                    }
                    if (Vector2.Distance(new Vector2(cur.x, cur.z), new Vector2(lastPos.x, lastPos.z)) > 0.35f)
                    {
                        lastPos = cur;
                        lastMovedAt = Time.realtimeSinceStartupAsDouble;
                    }
                    else if (Time.realtimeSinceStartupAsDouble - lastMovedAt > StallSeconds)
                    {
                        Log($"walk {label}: stalled at ({cur.x:F1},{cur.z:F1}) dist={dist:F1} — stopping leg");
                        break;
                    }

                    var cam = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera : Camera.main;
                    Vector3 fwd = cam != null ? new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z).normalized : Vector3.forward;
                    Vector3 right = cam != null ? new Vector3(cam.transform.right.x, 0f, cam.transform.right.z).normalized : Vector3.right;
                    Vector3 want = new Vector3(delta.x, 0f, delta.y).normalized;
                    Vector2 stick = new Vector2(Vector3.Dot(want, right), Vector3.Dot(want, fwd));
                    if (stick.sqrMagnitude > 1e-4f) stick.Normalize();
                    GameInput.SyntheticStick = stick;
                    yield return null;
                }
            }
            finally
            {
                GameInput.SyntheticStick = Vector2.zero;
            }
            yield return Frames(10, $"settle after {label}");
        }

        private IEnumerator LoadDevSave(int save)
        {
            string prevLevel = Host.View.Current?.World.Level ?? "";
            long prevDecoded = Host.View.Decoded;
            if (!Host.Game!.RequestDevSave(save)) { _failures.Add($"devsave {save}: {Host.Game.LastError}"); yield break; }
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 3.0)
            {
                Progress($"starting devsave {save}");
                var s = Host.View.Current;
                if (s != null && (s.World.MapChange || s.World.SceneLoading || s.World.Level != prevLevel || Host.View.Decoded > prevDecoded + 4))
                    break;
                yield return null;
            }
            yield return WaitSettled(18, $"devsave {save}");
        }

        private IEnumerator CaptureRoomMatrix(string prefix, bool shortMatrix = false)
        {
            var s = Host.View.Current;
            var w = StateView3D.Instance!;
            string key = ShadowRule.Key(s?.World.Level ?? "");
            string stem = $"{_tag}_{prefix}_{key}";
            Host.HoldPause(this, true);
            yield return Frames(4, $"hold {stem}");

            // 1. Remastered High + SSAO On
            yield return SetMode(classic: false, shadows: ShadowLevel.High, blobOff: false, ao: true, $"{stem} high-ao");
            LogDiagnostics($"{stem}[high-ao]");
            yield return CaptureJpg($"{stem}_high_ao.jpg");

            if (!shortMatrix)
            {
                // 2. Remastered Low + SSAO On
                yield return SetMode(classic: false, shadows: ShadowLevel.Low, blobOff: false, ao: true, $"{stem} low-ao");
                LogDiagnostics($"{stem}[low-ao]");
                yield return CaptureJpg($"{stem}_low_ao.jpg");
            }

            // 3. Remastered Off + Blob On + SSAO On
            yield return SetMode(classic: false, shadows: ShadowLevel.Off, blobOff: false, ao: true, $"{stem} off-blob");
            LogDiagnostics($"{stem}[off-blob]");
            yield return CaptureJpg($"{stem}_off_blob.jpg");

            if (!shortMatrix)
            {
                // 4. Remastered Off + Blob Off + SSAO On
                yield return SetMode(classic: false, shadows: ShadowLevel.Off, blobOff: true, ao: true, $"{stem} off-noblob");
                yield return CaptureJpg($"{stem}_off_noblob.jpg");

                // 5. Remastered High + SSAO Off
                yield return SetMode(classic: false, shadows: ShadowLevel.High, blobOff: false, ao: false, $"{stem} high-noao");
                yield return CaptureJpg($"{stem}_high_noao.jpg");

                // 6. Classic
                yield return SetMode(classic: true, shadows: ShadowLevel.Off, blobOff: false, ao: false, $"{stem} classic");
                LogDiagnostics($"{stem}[classic]");
                yield return CaptureJpg($"{stem}_classic.jpg");
            }

            // Restore Remastered High + SSAO On
            yield return SetMode(classic: false, shadows: ShadowLevel.High, blobOff: false, ao: true, $"{stem} restore");
            Host.HoldPause(this, false);
            yield return Frames(2, $"unhold {stem}");
        }

        private IEnumerator SetMode(bool classic, ShadowLevel shadows, bool blobOff, bool ao, string where)
        {
            if (!LiveLook.Pinned) LiveLook.Set(classic, "room-shadow-mode");
            GroundShadowView.ForceDisabled = blobOff;
            UI.OptionsPanel.ApplyShadowsForRun((int)shadows);
            AmbientOcclusionRuntime.SetOverride(ao);
            yield return Frames(8, where);
        }

        private void LogDiagnostics(string tag)
        {
            var s = Host.View.Current;
            var w = StateView3D.Instance;
            if (s == null || w == null) return;
            var r = w.RebuiltRoom;
            var sh = ShadowView.Current;
            bool kw = Shader.IsKeywordEnabled("FFXU_SHADOWS");
            Vector3 toward = Vector3.zero, keyCol = Vector3.zero, amb = Vector3.zero;
            if (s.Look is { Valid: true } look)
            {
                amb = look.Ambient + look.CharacterAmbient;
                if (look.Lights.Count > 0)
                {
                    var l = look.Lights[0];
                    toward = ShadowView.KeyLightDirection(l);
                    keyCol = l.Colour * Mathf.Max(l.Level, 0f);
                }
            }
            int mapParts = w.MapParts?.Count ?? 0;
            int mapRecv = 0, mapCast = 0;
            if (w.MapParts != null)
            {
                for (int i = 0; i < w.MapParts.Count; i++)
                {
                    var rend = w.MapParts[i].Renderer;
                    if (rend == null || !rend.enabled) continue;
                    if (rend.shadowCastingMode != ShadowCastingMode.Off) mapCast++;
                    foreach (var m in rend.sharedMaterials)
                        if (m != null && m.HasProperty("_ShadowReceive") && m.GetFloat("_ShadowReceive") > 0.5f) { mapRecv++; break; }
                }
            }
            var floorR = r != null ? r.FloorOf(r.Scene) : null;
            int actorsShown = 0;
            var actors = Host.View.Actors();
            var actorSummary = new List<string>();
            for (int i = 0; i < actors.Count; i++)
            {
                var f = actors[i];
                if (!f.Shown || f.Actor.Hidden != 0 || f.Actor.Alpha <= 0.05f || f.Actor.Parent >= 0 || f.Actor.Kind > 3) continue;
                var root = w.ActorRoot(f.Actor.Slot);
                if (root == null || !root.gameObject.activeInHierarchy) continue;
                actorsShown++;
                if (actorSummary.Count < 8)
                    actorSummary.Add(FormattableString.Invariant($"{f.Actor.Model}@({root.position.x:F1},{root.position.y:F1},{root.position.z:F1})"));
            }
            Log(string.Format(CultureInfo.InvariantCulture,
                "diag {0}: map={1} {2} rebuilt={3} layersOnly={4} scene={5} planes={6} floorOn={7} map3d={8}(recv={9},cast={10}) kw={11} fb={12} gs={13}(n={14}) ao={15} sh={16} keyLum={17:F2} ambLum={18:F2} actors={19} [{20}]",
                tag, s.World.Map, ShadowRule.Key(s.World.Level), w.RoomRebuilt, w.LayersOnly,
                r?.Scene ?? -1, r?.PlaneCount ?? 0, floorR?.enabled == true,
                mapParts, mapRecv, mapCast,
                kw, ShadowView.FallbackActive, GroundShadowView.Active, GroundShadowView.CasterCount, AmbientOcclusionRuntime.Active,
                sh, 0.299f * keyCol.x + 0.587f * keyCol.y + 0.114f * keyCol.z,
                0.299f * amb.x + 0.587f * amb.y + 0.114f * amb.z,
                actorsShown, string.Join(", ", actorSummary)));
        }

        private IEnumerator RunCensus(List<int> maps)
        {
            int warpBase = GameSettings.Int("room-shadow-base-save", 7);
            _censusRows.Add("map\tkey\trebuilt\thas_floor\tscene\tplanes\tfloor_on\tmap3d\tkw_hi\tgs_hi\tfb_hi\tao_hi\telev_hi\tstr_hi\tplane_recv\tplane_dn\tplane_maskz\tfloor_pull\tkw_off\tgs_off\tissues");
            int checkedCount = 0;
            for (int i = 0; i < maps.Count; i++)
            {
                int map = maps[i];
                if (Host.View.Current?.World.Map != map)
                {
                    if (!Host.Game!.RequestMapJump(map, 0))
                    {
                        yield return LoadDevSave(warpBase);
                        if (Host.View.Current?.World.Map != map && !Host.Game.RequestMapJump(map, 0))
                        {
                            _censusRows.Add($"{map}\t-\t0\t0\t-1\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\twarp-refused");
                            _failures.Add($"map {map}: warp refused");
                            continue;
                        }
                    }
                    yield return WaitMap(map, 14);
                    // Some story-locked maps reject direct warps without returning false; retry once from warpBase.
                    if (Host.View.Current?.World.Map != map)
                    {
                        yield return LoadDevSave(warpBase);
                        if (Host.View.Current?.World.Map != map && Host.Game.RequestMapJump(map, 0))
                            yield return WaitMap(map, 18);
                    }
                }
                var s = Host.View.Current;
                var w = StateView3D.Instance!;
                if (s == null || s.World.Map != map)
                {
                    _censusRows.Add($"{map}\t-\t0\t0\t-1\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tnever-arrived:{s?.World.Map ?? -1}");
                    _failures.Add($"map {map}: never arrived (at {s?.World.Map ?? -1})");
                    continue;
                }
                string key = ShadowRule.Key(s.World.Level ?? "");
                var r = w.RebuiltRoom;
                if (r == null || !r.Drawing)
                {
                    _censusRows.Add($"{map}\t{key}\t0\t{(w.HasShadowFloor ? 1 : 0)}\t-1\t0\t0\t{w.MapParts?.Count ?? 0}\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tnot-rebuilt:{r?.Why ?? "none"}");
                    _failures.Add($"{key}(map {map}): not-rebuilt({r?.Why ?? "none"})");
                    continue;
                }
                checkedCount++;
                Host.HoldPause(this, true);
                yield return SetMode(classic: false, shadows: ShadowLevel.High, blobOff: false, ao: true, $"census {key} high");
                bool kwHi = Shader.IsKeywordEnabled("FFXU_SHADOWS");
                bool gsHi = GroundShadowView.Active;
                bool fbHi = ShadowView.FallbackActive;
                bool aoHi = AmbientOcclusionRuntime.Active;
                var sh = ShadowView.Current;
                float elevHi = ShadowRule.Elevation(sh.Travel);
                float strHi = sh.Strength;
                var floorR = r.FloorOf(r.Scene);
                bool floorOn = floorR != null && floorR.enabled;
                float floorPull = floorR != null && floorR.sharedMaterial != null && floorR.sharedMaterial.HasProperty("_FloorPull")
                    ? floorR.sharedMaterial.GetFloat("_FloorPull") : 0f;
                r.AuditPlanes(out int planeRecv, out int planeDn, out int planeMaskZ);

                var issues = new List<string>();
                // Rule invariants:
                // 1. Single shadow source per actor (never real-time + blob together, and never zero when actors are visible).
                if (kwHi && gsHi) issues.Add("double-shadow-hi");
                bool anyActor = false;
                var actors = Host.View.Actors();
                for (int ai = 0; ai < actors.Count; ai++)
                {
                    var af = actors[ai];
                    if (GroundShadowRule.ShouldCast(af.Actor.Kind, af.Shown, af.Actor.Alpha, af.Actor.Hidden, af.Actor.Parent, af.Actor.Model))
                    { anyActor = true; break; }
                }
                if (anyActor && !kwHi && !gsHi) issues.Add("no-shadow-source-hi");
                // 2. Active walk-mesh floor receiver present and zero positive camera pull.
                if (!floorOn || !w.HasShadowFloor) issues.Add("no-floor");
                if (floorPull > 1e-4f) issues.Add($"floor-pull={floorPull:F4}");
                // 3. No undressed plane receives shadows or runs DepthNormals; no MASK_DEPTH plane runs depth prepasses.
                if (planeRecv > 0) issues.Add($"plane-recv={planeRecv}");
                if (planeDn > 0) issues.Add($"plane-dn={planeDn}");
                if (planeMaskZ > 0) issues.Add($"plane-maskz={planeMaskZ}");
                // 4. SSAO suppressed on undressed rebuilt rooms.
                if (r.DressedCount == 0 && aoHi) issues.Add("ao-active");
                // 5. Rebuilt-room light elevation & strength bounds.
                if (kwHi && (elevHi < ShadowRule.RebuiltMinElevation - 0.5f || elevHi > ShadowRule.RebuiltMaxElevation + 0.5f))
                    issues.Add($"elev={elevHi:F1}");
                if (kwHi && strHi > ShadowRule.RebuiltMaxStrength + 0.01f) issues.Add($"str={strHi:F2}");

                yield return SetMode(classic: false, shadows: ShadowLevel.Off, blobOff: false, ao: true, $"census {key} off");
                bool kwOff = Shader.IsKeywordEnabled("FFXU_SHADOWS");
                bool gsOff = GroundShadowView.Active;
                if (kwOff) issues.Add("rt-on-when-off");

                Host.HoldPause(this, false);
                string iss = issues.Count == 0 ? "ok" : string.Join(",", issues);
                if (issues.Count > 0) _failures.Add($"{key}(map {map}): {iss}");
                _censusRows.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0}\t{1}\t1\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}\t{8}\t{9}\t{10}\t{11:F1}\t{12:F2}\t{13}\t{14}\t{15}\t{16:F4}\t{17}\t{18}\t{19}",
                    map, key, w.HasShadowFloor ? 1 : 0, r.Scene, r.PlaneCount, floorOn ? 1 : 0, w.MapParts?.Count ?? 0,
                    kwHi ? 1 : 0, gsHi ? 1 : 0, fbHi ? 1 : 0, aoHi ? 1 : 0, elevHi, strHi,
                    planeRecv, planeDn, planeMaskZ, floorPull, kwOff ? 1 : 0, gsOff ? 1 : 0, iss));
                Log(string.Format(CultureInfo.InvariantCulture,
                    "census {0} (map {1}): floor={2} hi(kw={3},gs={4},fb={5},ao={6},el={7:F0},str={8:F2}) planes(rcv={9},dn={10},mz={11}) off(kw={12},gs={13}) -> {14}",
                    key, map, floorOn, kwHi, gsHi, fbHi, aoHi, elevHi, strHi, planeRecv, planeDn, planeMaskZ, kwOff, gsOff, iss));
            }
            File.WriteAllLines(Path.Combine(_dir, $"{_tag}_census.tsv"), _censusRows);
            Log($"census complete: {checkedCount}/{maps.Count} rebuilt rooms checked, {_failures.Count} failure(s)");
        }

        private IEnumerator MeasureCost(int seconds)
        {
            Application.targetFrameRate = -1;
            Host.HoldPause(this, true);
            yield return SetMode(classic: false, shadows: ShadowLevel.High, blobOff: false, ao: true, "cost setup");
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var lines = new List<string>();
            for (int seg = 0; seg < 2; seg++)
            {
                yield return Frames(30, $"cost warm {seg}");
                var main = new List<double>(8192);
                var render = new List<double>(8192);
                var gpu = new List<double>(8192);
                var gap = new List<double>(8192);
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    Progress($"cost seg {seg}");
                    gap.Add(Time.unscaledDeltaTime * 1000.0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double wp = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0;
                        double wf = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0;
                        main.Add(Math.Max(0, recMain.LastValue * 1e-6 - wp - wf));
                    }
                    if (recRender.Valid && recRender.LastValue > 0) render.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpu.Add(recGpu.LastValue * 1e-6);
                }
                string line = string.Format(CultureInfo.InvariantCulture,
                    "cost tag={0} seg={1} frames={2} {3}x{4} main_work={5} render={6} gpu={7} gap={8}",
                    _tag, seg, gap.Count, Screen.width, Screen.height, Stats(main), Stats(render), Stats(gpu), Stats(gap));
                lines.Add(line);
                Log(line);
            }
            Host.HoldPause(this, false);
            Application.targetFrameRate = 60;
            File.WriteAllLines(Path.Combine(_dir, $"{_tag}_cost.txt"), lines);
        }

        private static string Stats(List<double> v)
        {
            if (v.Count == 0) return "-";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double P(double q) => v[Math.Min(v.Count - 1, Math.Max(0, (int)Math.Ceiling(v.Count * q) - 1))];
            return string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3}ms", sum / v.Count, P(.95), P(.99));
        }

        private IEnumerator WaitSettled(double maxSec, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + maxSec, since = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress(where);
                var s = Host.View.Current;
                var w = StateView3D.Instance;
                bool ok = s != null && w != null && !s.World.MapChange && !s.World.SceneLoading
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && !s.World.Level.StartsWith("/map/titl/", StringComparison.Ordinal)
                    && w.MapLevel == s.World.Level && w.ModelsPending == 0
                    && (w.RebuiltRoom == null || w.RebuiltRoom.Drawing || w.RebuiltRoom.Built);
                if (ok) { if (since < 0) since = Time.realtimeSinceStartupAsDouble; if (Time.realtimeSinceStartupAsDouble - since > 0.8) yield break; }
                else since = -1;
                yield return null;
            }
        }

        private IEnumerator WaitMap(int map, double maxSec)
        {
            double end = Time.realtimeSinceStartupAsDouble + maxSec, since = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress($"waiting map {map}");
                var s = Host.View.Current;
                var w = StateView3D.Instance;
                bool ok = WarpWait.IsReady(Host, map) && s != null && w != null && !s.World.SceneLoading
                    && w.ModelsPending == 0
                    && (w.RebuiltRoom == null || w.RebuiltRoom.Drawing || w.RebuiltRoom.Built);
                if (ok) { if (since < 0) since = Time.realtimeSinceStartupAsDouble; if (Time.realtimeSinceStartupAsDouble - since > 0.8) yield break; }
                else since = -1;
                yield return null;
            }
        }

        private IEnumerator CaptureJpg(string fileName)
        {
            yield return new WaitForEndOfFrame();
            var raw = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(raw.width, raw.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(raw.GetPixels32());
            rgb.Apply(false, false);
            Destroy(raw);
            File.WriteAllBytes(Path.Combine(_dir, fileName), rgb.EncodeToJPG(90));
            Destroy(rgb);
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            RestoreDefaults();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-room-shadows: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.0f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
