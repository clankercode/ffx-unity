// FFXU (lane B159, missing-geometry): targeted case verification (before/after pictures, both looks, 16:9 & 21:9)
// and whole-game field + battle missing-geometry census.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Water;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B159 self-test harness:
    /// <list type="bullet">
    /// <item><c>--selftest-missing-geo-case=TAG --missing-geo-out=DIR [--missing-geo-walk=SECS]
    /// [--missing-geo-key=UpArrow] [--battle=F,G,N] [--missing-geo-extra-cam=NAME:fx,fy,fz,tx,ty,tz,fov]</c>:
    /// captures matched Remastered and Classic PNGs for a loaded save/battle and logs the scene geometry audit and
    /// per-actor visibility/rigid-part status.</item>
    /// <item><c>--selftest-missing-geo-census=OUT_TSV [--missing-geo-saves=1,2,...] [--missing-geo-warps=7:16,7:47,...]
    /// [--missing-geo-battles=7:15,0,0;...]</c>:
    /// walks developer saves, warped field rooms, and battle scenes, auditing game drawn meshes/actors vs FFXU drawn
    /// meshes/actors in both Remastered and Classic at the current viewport aspect.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class MissingGeometrySelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const int MemoCheckMap = 0x15c;
        private const int LoopDemoMap = 0x15d;

        private string? _caseTag;
        private string? _outDir;
        private string? _censusTsv;
        private float _walkSeconds;
        private Key _walkKey = Key.UpArrow;
        private string? _battleArg;
        private string? _extraCamArg;
        private readonly List<(string Kind, int DevSave, int A, int B, int C)> _entries = new();
        private readonly SelfTestInput _input = new();
        private bool _done;
        private double _deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? caseTag = GameSettings.Arg("selftest-missing-geo-case");
            string? censusTsv = GameSettings.Arg("selftest-missing-geo-census");
            if (string.IsNullOrEmpty(caseTag) && string.IsNullOrEmpty(censusTsv)) return;
            var go = new GameObject("Missing geometry self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<MissingGeometrySelfTest>();
            t._caseTag = caseTag;
            t._outDir = GameSettings.Arg("missing-geo-out");
            t._censusTsv = censusTsv;
            if (float.TryParse(GameSettings.Arg("missing-geo-walk"), NumberStyles.Float, CultureInfo.InvariantCulture, out float ws))
                t._walkSeconds = ws;
            if (GameSettings.Arg("missing-geo-key") is { Length: > 0 } k && Enum.TryParse(k, true, out Key parsedKey))
                t._walkKey = parsedKey;
            t._battleArg = GameSettings.Arg("battle");
            t._extraCamArg = GameSettings.Arg("missing-geo-extra-cam");
            t.ParseEntries();
        }

        private void ParseEntries()
        {
            if (GameSettings.Arg("missing-geo-saves") is { Length: > 0 } savesArg)
            {
                foreach (var tok in savesArg.Split(','))
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) && s > 0)
                        _entries.Add(("save", s, 0, 0, 0));
            }
            if (GameSettings.Arg("missing-geo-warps") is { Length: > 0 } warpsArg)
            {
                foreach (var tok in warpsArg.Split(','))
                {
                    var p = tok.Trim().Split(':');
                    if (p.Length >= 2 && int.TryParse(p[0], out int s) && int.TryParse(p[1], out int m))
                    {
                        int ent = p.Length >= 3 && int.TryParse(p[2], out int e) ? e : 0;
                        _entries.Add(("warp", s, m, ent, 0));
                    }
                }
            }
            if (GameSettings.Arg("missing-geo-battles") is { Length: > 0 } btlsArg)
            {
                foreach (var tok in btlsArg.Split(';'))
                {
                    var p = tok.Trim().Split(':');
                    if (p.Length == 2 && int.TryParse(p[0], out int s))
                    {
                        var b = p[1].Split(',');
                        if (b.Length == 3 && int.TryParse(b[0], out int f) && int.TryParse(b[1], out int g) && int.TryParse(b[2], out int fm))
                            _entries.Add(("battle", s, f, g, fm));
                    }
                }
            }
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            StartCoroutine(!string.IsNullOrEmpty(_censusTsv) ? RunCensus() : RunCase());
        }

        private void OnDestroy()
        {
            _input.Dispose();
            if (StateView3D.Instance != null) StateView3D.Instance.CloseUp = null;
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble >= _deadline;

        private static void HideDebugOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private IEnumerator WaitSeconds(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!Late() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private IEnumerator CapturePng(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
        }

        private static string ResolvePath(string raw) =>
            Path.IsPathRooted(raw) ? raw : Path.GetFullPath(Path.Combine(Paths.Data, raw));

        private IEnumerator RunCase()
        {
            while (!Late() && (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null))
                yield return null;
            if (Late()) { Finish(false, "timed out waiting for boot"); yield break; }

            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            HideDebugOverlays();

            // Wait for loaded save/map to settle
            double settleFrom = -1;
            while (!Late())
            {
                var s = host.View.Current;
                bool ready = s != null && !host.StartupPackPending
                    && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap
                    && MapPrefetch.IsMapLevel(s.World.Level)
                    && world.MapLevel == s.World.Level
                    && !s.World.MapChange && !s.World.SceneLoading && !world.LoadHolding
                    && world.ModelsPending == 0;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom >= 1.5) break;
                yield return null;
            }
            if (Late()) { Finish(false, "timed out waiting for room settle"); yield break; }

            // Optional battle launch (e.g. --battle=15,0,0 for Oblitzerator + Crane)
            if (!string.IsNullOrEmpty(_battleArg))
            {
                var bp = _battleArg.Split(',');
                if (bp.Length != 3 || !int.TryParse(bp[0], out int f) || !int.TryParse(bp[1], out int g) || !int.TryParse(bp[2], out int fm))
                {
                    Finish(false, $"bad --battle={_battleArg}");
                    yield break;
                }
                if (!host.Game!.RequestBattle(f, g, fm))
                {
                    Finish(false, $"RequestBattle({f},{g},{fm}) failed: {host.Game.LastError}");
                    yield break;
                }
                double bSettle = -1;
                while (!Late())
                {
                    var s = host.View.Current;
                    bool bReady = s != null && s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
                        && !world.LoadHolding && world.MapLevel == s.World.Level && world.ModelsPending == 0;
                    if (bReady && bSettle < 0) bSettle = Time.realtimeSinceStartupAsDouble;
                    if (!bReady) bSettle = -1;
                    if (bSettle >= 0 && Time.realtimeSinceStartupAsDouble - bSettle >= 2.5) break;
                    yield return null;
                }
                if (Late()) { Finish(false, "timed out waiting for battle settle"); yield break; }
            }

            // Optional walk so the camera/leader reaches the target view (e.g. lchb01 dock, ptkl16 pier)
            if (_walkSeconds > 0f)
            {
                _input.Press(_walkKey);
                yield return WaitSeconds(_walkSeconds);
                _input.Press();
                yield return WaitSeconds(0.8);
            }

            // Let CutsceneCap fade out cleanly when in field control
            double capWait = Time.realtimeSinceStartupAsDouble + 1.5;
            while (!Late() && Time.realtimeSinceStartupAsDouble < capWait && CutsceneCap.Shown > 0.01f)
                yield return null;

            string outDir = ResolvePath(_outDir ?? "missing-geo-cases");
            Directory.CreateDirectory(outDir);
            string tag = _caseTag ?? "case";

            // Freeze snapshot so Remastered & Classic pictures match frame-for-frame
            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            yield return WaitFrames(4);

            yield return SnapBothLooks(host, world, Path.Combine(outDir, tag));

            if (!string.IsNullOrEmpty(_extraCamArg))
            {
                // Format: name:fx,fy,fz,tx,ty,tz,fov (multiple separated by ';')
                foreach (var entry in _extraCamArg.Split(';'))
                {
                    var parts = entry.Split(':');
                    if (parts.Length != 2) continue;
                    var nums = parts[1].Split(',');
                    if (nums.Length < 6) continue;
                    if (float.TryParse(nums[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float fx)
                        && float.TryParse(nums[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float fy)
                        && float.TryParse(nums[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float fz)
                        && float.TryParse(nums[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)
                        && float.TryParse(nums[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty)
                        && float.TryParse(nums[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float tz))
                    {
                        float fov = nums.Length >= 7 && float.TryParse(nums[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float fv) ? fv : 38f;
                        world.CloseUp = (new Vector3(fx, fy, fz), new Vector3(tx, ty, tz));
                        world.CloseUpFov = fov;
                        yield return WaitFrames(5);
                        yield return SnapBothLooks(host, world, Path.Combine(outDir, $"{tag}_{parts[0]}"));
                        world.CloseUp = null;
                    }
                }
            }

            GameStateView.Frozen = false;
            host.HoldPause(this, false);
            Finish(true, $"captured {tag} ({Screen.width}x{Screen.height})");
        }

        private IEnumerator SnapBothLooks(GameHost host, StateView3D world, string prefix)
        {
            var s = host.View.Current!;
            // Remastered
            LiveLook.Set(false, "missing-geo");
            yield return WaitFrames(6);
            var remAudit = world.AuditSceneGeometry(s, host.View);
            LogAudit(prefix + "_rem", s, host.View, world, remAudit);
            yield return CapturePng(prefix + "_rem.png");

            // Classic
            LiveLook.Set(true, "missing-geo");
            yield return WaitFrames(6);
            var claAudit = world.AuditSceneGeometry(s, host.View);
            LogAudit(prefix + "_cla", s, host.View, world, claAudit);
            yield return CapturePng(prefix + "_cla.png");

            LiveLook.Set(false, "missing-geo");
            yield return WaitFrames(2);
        }

        private static void LogAudit(string label, Api.Snapshot s, GameStateView view, StateView3D world, StateView3D.SceneGeometryAudit a)
        {
            Debug.Log(FormattableString.Invariant(
                $"ffx missing-geo: {label} map={s.World.Map} level={s.World.Level} {Screen.width}x{Screen.height} obj={a.FfxuObjMeshes}/{a.GameObjMeshes} (unmatched={a.UnmatchedObjMeshes} forceOff={a.ForceOffObjMeshes} waterMir={a.WaterMirroredHidden}) actors={a.FfxuActorsDrawn}/{a.GameActorsDrawn}+w{a.WiderFrustumActors} rigid={a.ActorRigidPosed}/{a.ActorRigidParts} notes=[{a.MissingNames}]"));
            var cam = StateView3D.ClassicCamera;
            foreach (var f in view.Actors())
            {
                var act = f.Actor;
                var vp = cam != null ? cam.WorldToViewportPoint(f.Root.Origin) : Vector3.zero;
                var inst = world.ActorModel(act.Slot);
                int parts = inst != null ? inst.Parts.Count : 0;
                Debug.Log(FormattableString.Invariant(
                    $"ffx missing-geo actor: {label} slot={act.Slot} model={act.Model} hidden=0x{act.Hidden:x} drawn={act.Drawn} shown={f.Shown} parts={parts} vp=({vp.x:F2},{vp.y:F2},{vp.z:F1}) pos=({f.Root.Origin.x:F1},{f.Root.Origin.y:F1},{f.Root.Origin.z:F1})"));
            }
        }

        private IEnumerator RunCensus()
        {
            while (!Late() && (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null))
                yield return null;
            if (Late()) { Finish(false, "timed out waiting for boot"); yield break; }

            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            HideDebugOverlays();

            // Wait for initial save/room to be ready before requesting jumps
            while (!Late() && (host.View.Current == null || host.View.Current.Update < 35))
                yield return null;

            var tsv = new StringBuilder(16384);
            tsv.AppendLine("entry\tmap\tlevel\tscreen\tlook\tgame_obj\tffxu_obj\tunmatched_obj\tforce_off_obj\twater_mirrored\tgame_actors\twider_frustum_actors\tffxu_actors\tactor_rigid_parts\tactor_rigid_posed\tfewer\tnotes");

            int checkedRooms = 0, affectedRooms = 0, unreachable = 0;
            for (int i = 0; i < _entries.Count && !Late(); i++)
            {
                var e = _entries[i];
                string label = e.Kind == "save" ? $"devsave:{e.DevSave}"
                    : e.Kind == "warp" ? $"warp:{e.DevSave}->{e.A}"
                    : $"battle:{e.DevSave}:{e.A},{e.B},{e.C}";

                string? err = null;
                yield return LoadDevSave(host, e.DevSave, m => err = m);
                if (err != null)
                {
                    tsv.AppendLine($"{label}\t-1\t\t{Screen.width}x{Screen.height}\tboth\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tunreachable:{err}");
                    unreachable++;
                    continue;
                }

                if (e.Kind == "warp")
                {
                    yield return WaitSeconds(0.5);
                    yield return WarpToMap(host, e.A, e.B, m => err = m);
                    if (err != null)
                    {
                        tsv.AppendLine($"{label}\t{e.A}\t\t{Screen.width}x{Screen.height}\tboth\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tunreachable:{err}");
                        unreachable++;
                        continue;
                    }
                }
                else if (e.Kind == "battle")
                {
                    yield return WaitSeconds(0.5);
                    yield return StartBattle(host, e.A, e.B, e.C, m => err = m);
                    if (err != null)
                    {
                        tsv.AppendLine($"{label}\t-1\t\t{Screen.width}x{Screen.height}\tboth\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tunreachable:{err}");
                        unreachable++;
                        continue;
                    }
                }

                // Wait briefly for foliage/water/actors to settle, and let any immediate map transition or model load finish.
                yield return WaitSeconds(1.2);
                double settleDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < settleDeadline)
                {
                    var cur = host.View.Current;
                    if (cur != null && MapPrefetch.IsMapLevel(cur.World.Level)
                        && !cur.World.MapChange && !cur.World.SceneLoading
                        && !world.LoadHolding && world.MapLevel == cur.World.Level && world.ModelsPending == 0)
                        break;
                    yield return null;
                }
                var s = host.View.Current;
                if (s == null || !MapPrefetch.IsMapLevel(s.World.Level) || world.MapLevel != s.World.Level)
                {
                    tsv.AppendLine($"{label}\t{s?.World.Map ?? -1}\t{s?.World.Level ?? ""}\t{Screen.width}x{Screen.height}\tboth\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\t0\tunreachable:not_a_map");
                    unreachable++;
                    continue;
                }

                checkedRooms++;
                bool roomAffected = false;
                host.HoldPause(this, true);
                GameStateView.Frozen = true;
                yield return WaitFrames(2);
                for (int li = 0; li < 2; li++)
                {
                    bool classic = li == 1;
                    LiveLook.Set(classic, "missing-geo-census");
                    yield return WaitFrames(5);
                    s = host.View.Current!;
                    var a = world.AuditSceneGeometry(s, host.View);
                    bool fewer = a.FfxuObjMeshes < a.GameObjMeshes
                        || a.FfxuActorsDrawn < a.GameActorsDrawn + a.WiderFrustumActors
                        || a.ActorRigidPosed < a.ActorRigidParts;
                    if (fewer) roomAffected = true;
                    string look = classic ? "classic" : "remastered";
                    tsv.AppendLine(FormattableString.Invariant(
                        $"{label}\t{s.World.Map}\t{s.World.Level}\t{Screen.width}x{Screen.height}\t{look}\t{a.GameObjMeshes}\t{a.FfxuObjMeshes}\t{a.UnmatchedObjMeshes}\t{a.ForceOffObjMeshes}\t{a.WaterMirroredHidden}\t{a.GameActorsDrawn}\t{a.WiderFrustumActors}\t{a.FfxuActorsDrawn}\t{a.ActorRigidParts}\t{a.ActorRigidPosed}\t{(fewer ? 1 : 0)}\t{a.MissingNames}"));
                }
                GameStateView.Frozen = false;
                host.HoldPause(this, false);
                if (roomAffected) affectedRooms++;
                LiveLook.Set(false, "missing-geo-census");
                yield return WaitFrames(2);
            }

            string outPath = ResolvePath(_censusTsv!);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, tsv.ToString());
            Debug.Log($"ffx missing-geo-census: wrote {outPath} ({checkedRooms} rooms checked, {affectedRooms} with fewer/hidden geometry, {unreachable} unreachable)");
            Finish(true, $"census {checkedRooms} rooms checked, {affectedRooms} affected, {unreachable} unreachable");
        }

        private IEnumerator LoadDevSave(GameHost host, int save, Action<string?> onError)
        {
            var game = host.Game!;
            string? prevLevel = host.View.Current?.World.Level;
            if (!game.RequestDevSave(save)) { onError($"refused:{game.LastError}"); yield break; }
            double startT = Time.realtimeSinceStartupAsDouble;
            double beginWait = startT + 2.5;
            bool sawTransition = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < beginWait)
            {
                var s = host.View.Current;
                if (s != null && (s.World.MapChange || s.World.Level != prevLevel)) { sawTransition = true; break; }
                yield return null;
            }
            double loadDeadline = Time.realtimeSinceStartupAsDouble + 14.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < loadDeadline)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && !s.World.MapChange && w != null && !w.LoadHolding && w.MapLevel == s.World.Level
                    && w.ModelsPending == 0 && MapPrefetch.IsMapLevel(s.World.Level)
                    && s.World.Map != TitleMap && s.World.Map != MemoCheckMap && s.World.Map != LoopDemoMap
                    && (sawTransition || Time.realtimeSinceStartupAsDouble - startT >= 1.5))
                {
                    onError(null);
                    yield break;
                }
                yield return null;
            }
            onError($"timeout_at_{host.View.Current?.World.Map}_{host.View.Current?.World.Level}");
        }

        private IEnumerator WarpToMap(GameHost host, int targetMap, int entrance, Action<string?> onError)
        {
            var game = host.Game!;
            if (host.View.Current?.World.Map == targetMap) { onError(null); yield break; }
            double reqDeadline = Time.realtimeSinceStartupAsDouble + 6.0;
            bool accepted = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < reqDeadline)
            {
                if (game.RequestMapJump(targetMap, entrance)) { accepted = true; break; }
                yield return WaitSeconds(0.25);
            }
            if (!accepted) { onError($"jump_refused:{game.LastError}"); yield break; }
            double loadDeadline = Time.realtimeSinceStartupAsDouble + 14.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < loadDeadline)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && s.World.Map == targetMap && !s.World.MapChange && w != null && !w.LoadHolding
                    && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    onError(null);
                    yield break;
                }
                yield return null;
            }
            onError($"jump_timeout_at_{host.View.Current?.World.Map}_{host.View.Current?.World.Level}");
        }

        private IEnumerator StartBattle(GameHost host, int field, int group, int formation, Action<string?> onError)
        {
            var game = host.Game!;
            double reqDeadline = Time.realtimeSinceStartupAsDouble + 6.0;
            bool accepted = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < reqDeadline)
            {
                if (game.RequestBattle(field, group, formation)) { accepted = true; break; }
                yield return WaitSeconds(0.25);
            }
            if (!accepted) { onError($"battle_refused:{game.LastError}"); yield break; }
            double loadDeadline = Time.realtimeSinceStartupAsDouble + 20.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < loadDeadline)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
                    && w != null && !w.LoadHolding && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    onError(null);
                    yield break;
                }
                yield return null;
            }
            onError($"battle_timeout_at_{host.View.Current?.World.Map}_{host.View.Current?.World.Level}");
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest missing-geometry: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(QuitSoon(pass));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
