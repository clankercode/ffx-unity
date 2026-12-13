// FFXU (lane B114, char-shadows): cross-room character shadow census, before/after pictures, 60 fps walk clip, and frame-work cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Lane B114 diagnostic and verification harness (<c>--selftest-char-shadows</c>):
    /// <list type="bullet">
    /// <item><c>--census-saves=1,2,...</c>, <c>--census-warps=17,42,...</c>, <c>--census-battle=3,0,0</c>: audits the
    /// party leader's shadow across field rooms and battle (caster flags, floor material/receive flag, key light vs.
    /// ambient, <see cref="ShadowRule"/> output, camera distance &amp; URP cascade, and isolated on-screen ground
    /// luminance contrast for Shadows High and Low).</item>
    /// <item><c>--char-shadow-shots=s7,w17,...</c> (<c>--char-shadow-tag=before|after</c>): full-screen PNG pictures in
    /// Remastered (Game camera and Third person) at each target room.</item>
    /// <item><c>--char-shadow-walk=S</c>: 60 fps clip (1.5 s standing still + S s walking in Third person).</item>
    /// <item><c>--char-shadow-cost=S</c> (<c>--char-shadow-cost-rooms=s7,s15</c>): uncapped frame-work cost (main work,
    /// render thread, GPU, frame gap; mean/p95/p99) for Off, Low, High, Off.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class CharShadowCensusTest : MonoBehaviour
    {
        private const double StallSeconds = 12;
        private string _dir = "";
        private string _where = "starting";
        private double _progress;
        private bool _finish;
        private Keyboard? _keys;
        private readonly List<string> _tsvRows = new List<string>();
        private readonly List<string> _failures = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-char-shadows"))
                new GameObject("Char shadow census").AddComponent<CharShadowCensusTest>();
        }

        private void Start()
        {
            string dir = GameSettings.Arg("census-out") ?? "char-shadow-census";
            _dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
            Directory.CreateDirectory(_dir);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private static void Log(string line) => Debug.Log("ffx char-shadow: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 120;
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds)
                {
                    Finish(false, $"stuck {StallSeconds:F0} s at: {_where}");
                    yield break;
                }
                yield return null;
            }
        }

        private static GameHost Host => GameHost.Instance!;

        private IEnumerator WaitFrames(int count, string where)
        {
            for (int i = 0; i < count; i++) { Progress(where); yield return null; }
        }

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator WaitBoot(double limitSeconds = 60)
        {
            double end = Time.realtimeSinceStartupAsDouble + limitSeconds;
            while (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null)
            {
                if (Time.realtimeSinceStartupAsDouble > end) yield break;
                Progress("waiting for boot");
                yield return null;
            }
        }

        private IEnumerator WaitRoomSettled(double maxSeconds, bool requireControl, int targetMap = -1)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double end = start + maxSeconds;
            double readySince = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress("waiting for room settle");
                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                var s = host?.View.Current;
                bool mapReady = s != null && world != null
                    && (targetMap >= 0 ? WarpWait.IsReady(host, targetMap) : WarpWait.IsReady(host, s.World.Map))
                    && !s.World.SceneLoading
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && world.ModelsPending == 0;
                bool hasParty = mapReady && FindLeader(host!, world!, out _, out _, out _);
                bool ctrlOk = !requireControl || (s != null && s.World.PlayerControl);
                // After 4.5s, accept a 3D map with a visible party character even if a cutscene holds control.
                bool relaxedOk = mapReady && hasParty && !world!.LayersOnly && (Time.realtimeSinceStartupAsDouble - start > 4.5);
                if ((mapReady && hasParty && ctrlOk) || (!requireControl && mapReady && hasParty) || relaxedOk)
                {
                    if (readySince < 0) readySince = Time.realtimeSinceStartupAsDouble;
                    if (Time.realtimeSinceStartupAsDouble - readySince >= 0.45) yield break;
                }
                else
                {
                    readySince = -1;
                }
                yield return null;
            }
        }

        private IEnumerator LoadDevSave(int save, double waitSeconds = 7.5, bool requireControl = true)
        {
            var game = Host.Game;
            if (game == null) yield break;
            string prevLevel = Host.View.Current?.World.Level ?? "";
            long prevUpdates = Host.View.Decoded;
            Progress($"loading devsave {save}");
            if (!game.RequestDevSave(save))
            {
                Log($"devsave {save} refused: {game.LastError}");
                yield break;
            }
            // Wait a moment for the save load to start before checking settle.
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 2.5)
            {
                Progress($"starting devsave {save}");
                var s = Host.View.Current;
                if (s != null && (s.World.MapChange || s.World.SceneLoading || s.World.Level != prevLevel || Host.View.Decoded > prevUpdates + 4))
                    break;
                yield return null;
            }
            yield return WaitRoomSettled(waitSeconds, requireControl);
        }

        private IEnumerator WarpTo(int map, int entrance = 0, double waitSeconds = 8.0)
        {
            var game = Host.Game;
            if (game == null) yield break;
            int prevMap = Host.View.Current?.World.Map ?? -1;
            Progress($"warping to map {map}");
            if (!game.RequestMapJump(map, entrance))
            {
                Log($"warp map {map} refused: {game.LastError}");
                yield break;
            }
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 4.0)
            {
                Progress($"entering map {map}");
                var s = Host.View.Current;
                if (s != null && (s.World.Map == map || s.World.MapChange || s.World.SceneLoading)) break;
                yield return null;
            }
            // B309 review: control as before; the 4.5 s relaxed rule already covers rooms that open in a cutscene
            yield return WaitRoomSettled(waitSeconds, requireControl: true, targetMap: map);
        }

        private IEnumerator LoadSpec(string spec)
        {
            // Formats: "s7" (devsave 7), "w17" (load devsave 7 then warp 17), "s13w53" (devsave 13 then warp 53),
            // "b7" (devsave 7 then battle 3,0,0), or "b7:8-0-4" (devsave 7 then battle 8,0,4)
            spec = spec.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(spec)) yield break;
            if (spec.StartsWith("b", StringComparison.Ordinal))
            {
                string body = spec.Substring(1);
                int field = 3, group = 0, formation = 0;
                int colon = body.IndexOf(':');
                if (colon >= 0)
                {
                    var parts = body.Substring(colon + 1).Split('-');
                    if (parts.Length == 3)
                    {
                        int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out field);
                        int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out group);
                        int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out formation);
                    }
                    body = body.Substring(0, colon);
                }
                int save = int.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sv) ? sv : 7;
                yield return LoadDevSave(save, 8.0, true);
                yield return EnterBattle(field, group, formation);
                yield break;
            }
            int wIdx = spec.IndexOf('w');
            if (spec.StartsWith("s", StringComparison.Ordinal) && wIdx > 0)
            {
                int save = int.Parse(spec.Substring(1, wIdx - 1), CultureInfo.InvariantCulture);
                int map = int.Parse(spec.Substring(wIdx + 1), CultureInfo.InvariantCulture);
                yield return LoadDevSave(save, 8.0, true);
                yield return WarpTo(map);
                yield break;
            }
            if (spec.StartsWith("s", StringComparison.Ordinal))
            {
                int save = int.Parse(spec.Substring(1), CultureInfo.InvariantCulture);
                yield return LoadDevSave(save, 8.0, true);
                yield break;
            }
            if (spec.StartsWith("w", StringComparison.Ordinal))
            {
                int map = int.Parse(spec.Substring(1), CultureInfo.InvariantCulture);
                yield return LoadDevSave(7, 8.0, true);
                yield return WarpTo(map);
                yield break;
            }
        }

        private IEnumerator EnterBattle(int field, int group, int formation)
        {
            var game = Host.Game;
            if (game == null) yield break;
            Progress($"requesting battle {field},{group},{formation}");
            if (!game.RequestBattle(field, group, formation))
            {
                Log($"battle {field},{group},{formation} refused: {game.LastError}");
                yield break;
            }
            double end = Time.realtimeSinceStartupAsDouble + 18.0;
            double readySince = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress("waiting for battle");
                var s = Host.View.Current;
                var w = StateView3D.Instance;
                bool ok = s != null && w != null && s.World.Battle && !s.World.SceneLoading && !s.World.MapChange
                    && w.ModelsPending == 0 && FindLeader(Host, w, out _, out _, out _);
                if (ok)
                {
                    if (readySince < 0) readySince = Time.realtimeSinceStartupAsDouble;
                    // Wait past the battle shatter transition so the settled 3D arena is measured/captured.
                    if (Time.realtimeSinceStartupAsDouble - readySince >= 4.5) yield break;
                }
                else readySince = -1;
                yield return null;
            }
        }

        private IEnumerator Run()
        {
            yield return WaitBoot(60);
            if (GameHost.Instance == null || !GameHost.Instance.Started)
            {
                Finish(false, "game host never started");
                yield break;
            }
            // Wait for initial devsave if one was passed.
            yield return WaitRoomSettled(12.0, requireControl: true);

            // 1. Census mode
            string? censusSavesArg = GameSettings.Arg("census-saves");
            string? censusWarpsArg = GameSettings.Arg("census-warps");
            string? censusBattleArg = GameSettings.Arg("census-battle");
            if (censusSavesArg != null || censusWarpsArg != null || censusBattleArg != null)
            {
                _tsvRows.Add(
                    "source\tmap\tlevel\tbattle\tctrl\tlayers_only\t" +
                    "leader_slot\tleader_model\tleader_rends\tleader_casters\tleader_mat_casters\tleader_shaders\t" +
                    "cam_dist\thigh_casc\tlow_casc\t" +
                    "raw_elev\traw_bear\tcam_ang\tkey_lum\tamb_lum\tcol_scale\t" +
                    "rule_str\trule_elev\tcur_str\tcur_elev\tkeyword\tgs_active\t" +
                    "floor_shader\tfloor_recv\tfloor_blend\tfloor_lum_hint\t" +
                    "on_screen\t" +
                    "hi_px4\thi_px10\thi_px20\thi_max_drop\thi_p90_drop\thi_lit_luma\thi_shd_luma\thi_contrast_pct\t" +
                    "lo_px4\tlo_px10\tlo_px20\tlo_max_drop\tlo_p90_drop\tlo_lit_luma\tlo_shd_luma\tlo_contrast_pct\t" +
                    "hi_gs_active\tlo_gs_active");

                bool measureThird = GameSettings.Flag("census-third");

                if (!string.IsNullOrEmpty(censusSavesArg))
                {
                    foreach (var tok in censusSavesArg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int save)) continue;
                        yield return LoadDevSave(save, 7.5, requireControl: true);
                        yield return AuditCurrentRoom($"save{save}", false);
                        if (measureThird) yield return AuditCurrentRoom($"save{save}-3p", true);
                    }
                }

                if (!string.IsNullOrEmpty(censusWarpsArg))
                {
                    foreach (var tok in censusWarpsArg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string t = tok.Trim();
                        int baseSave = 7;
                        int map;
                        int wIdx = t.IndexOf('w');
                        if (t.StartsWith("s", StringComparison.OrdinalIgnoreCase) && wIdx > 0)
                        {
                            baseSave = int.Parse(t.Substring(1, wIdx - 1), CultureInfo.InvariantCulture);
                            map = int.Parse(t.Substring(wIdx + 1), CultureInfo.InvariantCulture);
                        }
                        else if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out map))
                        {
                            continue;
                        }
                        yield return LoadDevSave(baseSave, 7.0, requireControl: true);
                        yield return WarpTo(map, 0, 8.0);
                        yield return AuditCurrentRoom($"warp{map}", false);
                        if (measureThird) yield return AuditCurrentRoom($"warp{map}-3p", true);
                    }
                }

                if (!string.IsNullOrEmpty(censusBattleArg))
                {
                    var parts = censusBattleArg.Split(',');
                    if (parts.Length == 3
                        && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)
                        && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)
                        && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    {
                        yield return LoadDevSave(7, 7.5, requireControl: true);
                        yield return EnterBattle(f, g, n);
                        yield return AuditCurrentRoom($"battle-{f}-{g}-{n}", false);
                    }
                }

                string tsvPath = Path.Combine(_dir, "census.tsv");
                File.WriteAllLines(tsvPath, _tsvRows);
                Log($"wrote {_tsvRows.Count - 1} census rows to {tsvPath}");
            }

            // 2. Pictures mode
            string? shotsArg = GameSettings.Arg("char-shadow-shots");
            if (!string.IsNullOrEmpty(shotsArg))
            {
                string tag = GameSettings.Arg("char-shadow-tag") ?? "shot";
                bool bothQualities = GameSettings.Flag("char-shadow-both-qualities");
                foreach (var spec in shotsArg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string s = spec.Trim();
                    yield return LoadSpec(s);
                    yield return CaptureRoomPictures(tag, s, bothQualities);
                }
            }

            // 3. Walk clip mode
            int walkSec = GameSettings.Int("char-shadow-walk", 0);
            if (walkSec > 0)
            {
                string? walkSpec = GameSettings.Arg("char-shadow-walk-room");
                if (!string.IsNullOrEmpty(walkSpec)) yield return LoadSpec(walkSpec);
                yield return CaptureWalkClip(walkSec);
            }

            // 4. Cost mode
            int costSec = GameSettings.Int("char-shadow-cost", 0);
            if (costSec > 0)
            {
                string? costRooms = GameSettings.Arg("char-shadow-cost-rooms");
                if (!string.IsNullOrEmpty(costRooms))
                {
                    foreach (var spec in costRooms.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        yield return LoadSpec(spec.Trim());
                        yield return MeasureCost(costSec, spec.Trim());
                    }
                }
                else
                {
                    yield return MeasureCost(costSec, "current");
                }
            }

            Finish(_failures.Count == 0, _failures.Count == 0 ? "done" : string.Join("; ", _failures));
        }

        // ---- Census audit -------------------------------------------------------------------------------------------

        private static bool FindLeader(GameHost host, StateView3D world, out ushort slot, out string model, out Transform? root)
        {
            slot = 0;
            model = "";
            root = null;
            var actors = host.View.Actors();
            // First pass: explicit player leader
            for (int i = 0; i < actors.Count; i++)
            {
                var f = actors[i];
                if (f.Shown && f.Actor.Player && f.Actor.Hidden == 0 && f.Actor.Alpha > 0.05f)
                {
                    var r = world.ActorRoot(f.Actor.Slot);
                    if (r != null && r.gameObject.activeInHierarchy)
                    {
                        slot = f.Actor.Slot;
                        model = f.Actor.Model ?? "";
                        root = r;
                        return true;
                    }
                }
            }
            // Second pass: first visible party character (kind 0, unattached) — battle or cutscene
            for (int i = 0; i < actors.Count; i++)
            {
                var f = actors[i];
                if (f.Shown && f.Actor.Kind == 0 && f.Actor.Parent < 0 && f.Actor.Hidden == 0 && f.Actor.Alpha > 0.05f && !string.IsNullOrEmpty(f.Actor.Model))
                {
                    var r = world.ActorRoot(f.Actor.Slot);
                    if (r != null && r.gameObject.activeInHierarchy)
                    {
                        slot = f.Actor.Slot;
                        model = f.Actor.Model ?? "";
                        root = r;
                        return true;
                    }
                }
            }
            return false;
        }

        private struct ShadowContrast
        {
            public bool OnScreen;
            public int Px4, Px10, Px20;
            public float MaxDrop, P90Drop, LitLuma, ShdLuma, ContrastPct;
            public bool GsActive;
        }

        private IEnumerator AuditCurrentRoom(string source, bool thirdPerson)
        {
            var host = Host;
            var world = StateView3D.Instance!;
            var s = host.View.Current;
            if (s == null) yield break;

            var modes = Cameras.CameraModes.Instance;
            if (thirdPerson)
            {
                if (!s.World.PlayerControl) yield break;
                modes?.Ask(Cameras.CameraMode.Third);
                yield return Seconds(0.6, $"{source}: third person");
            }
            else
            {
                modes?.Ask(Cameras.CameraMode.Game);
                yield return WaitFrames(3, $"{source}: game cam");
            }

            // Ensure High is active first so ShadowView updates the room.
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
            GroundShadowView.ForceDisabled = false;
            yield return WaitFrames(5, $"{source}: settle high");

            s = host.View.Current;
            if (s == null) yield break;
            string level = s.World.Level ?? "";
            string key = ShadowRule.Key(level);
            int map = s.World.Map;
            bool battle = s.World.Battle;
            bool ctrl = s.World.PlayerControl;
            bool layersOnly = world.LayersOnly;

            bool hasLeader = FindLeader(host, world, out ushort leaderSlot, out string leaderModel, out Transform? leaderRoot);
            var leaderRenderers = new List<Renderer>(16);
            int activeRends = 0, castingRends = 0, matCasters = 0;
            var shaderSet = new HashSet<string>(StringComparer.Ordinal);
            if (hasLeader)
            {
                world.Renderers(leaderSlot, leaderRenderers);
                for (int i = 0; i < leaderRenderers.Count; i++)
                {
                    var r = leaderRenderers[i];
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    activeRends++;
                    if (r.shadowCastingMode != ShadowCastingMode.Off) castingRends++;
                    bool anyCasterMat = false;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        if (m.shader != null) shaderSet.Add(m.shader.name);
                        if (m.GetShaderPassEnabled("ShadowCaster")) anyCasterMat = true;
                    }
                    if (anyCasterMat) matCasters++;
                }
            }

            var cam = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera : Camera.main;
            Vector3 leaderPos = leaderRoot != null ? leaderRoot.position : Vector3.zero;
            float camDist = (cam != null && leaderRoot != null) ? Vector3.Distance(cam.transform.position, leaderPos) : -1f;

            var urpHigh = ShadowSettings.For(ShadowLevel.High);
            var urpLow = ShadowSettings.For(ShadowLevel.Low);
            var activeUrp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Vector3 c4 = activeUrp != null ? activeUrp.cascade4Split : new Vector3(0.067f, 0.2f, 0.467f);
            float c2 = activeUrp != null ? activeUrp.cascade2Split : 0.2f;
            int highCasc = CascadeIndex(camDist, urpHigh.Distance, c4, 4);
            int lowCasc = CascadeIndex(camDist, urpLow.Distance, new Vector3(c2, 1f, 1f), 2);

            // Key light & ambient
            Vector3 toward = Vector3.zero, keyCol = Vector3.zero;
            if (s.Look is { Valid: true } look && look.Lights.Count > 0)
            {
                var l = look.Lights[0];
                toward = ShadowView.KeyLightDirection(l);
                keyCol = l.Colour * Mathf.Max(l.Level, 0f);
            }
            Vector3 ambient = s.Look is { Valid: true } a ? a.Ambient + a.CharacterAmbient : Vector3.one * 0.42f;
            Vector3 colScale = s.Look is { Valid: true } cs ? cs.ColourScale : Vector3.one;
            Vector3 rawTravel = toward.sqrMagnitude > 1e-8f ? -toward.normalized : Vector3.zero;
            float rawElev = ShadowRule.Elevation(rawTravel);
            float rawBear = rawTravel.sqrMagnitude > 1e-8f ? Mathf.Atan2(rawTravel.x, rawTravel.z) * Mathf.Rad2Deg : float.NaN;
            float camAng = (cam != null && rawTravel != Vector3.zero) ? Vector3.Angle(rawTravel, cam.transform.forward) : float.NaN;
            float keyLum = 0.299f * keyCol.x + 0.587f * keyCol.y + 0.114f * keyCol.z;
            float ambLum = 0.299f * ambient.x + 0.587f * ambient.y + 0.114f * ambient.z;
            var ruleLight = ShadowRule.For(level, toward, keyCol, ambient);
            var curLight = ShadowView.Current;
            bool kwOn = Shader.IsKeywordEnabled("FFXU_SHADOWS");
            bool gsActive = GroundShadowView.Active;

            // Inspect floor part under leader
            string floorShader = "none";
            float floorRecv = -1f;
            string floorBlend = "none";
            float floorLumHint = -1f;
            if (hasLeader && !layersOnly)
            {
                InspectFloorUnder(world.MapParts, leaderPos, out floorShader, out floorRecv, out floorBlend, out floorLumHint);
            }

            // Measure isolated leader shadow contrast in High and Low!
            ShadowContrast hi = default, lo = default;
            if (hasLeader && cam != null)
            {
                host.HoldPause(this, true);
                yield return WaitFrames(2, $"{source}: pause");

                yield return MeasureIsolatedShadow(cam, leaderPos, curLight.Travel, leaderRenderers, ShadowLevel.High, r => hi = r, source);
                yield return MeasureIsolatedShadow(cam, leaderPos, curLight.Travel, leaderRenderers, ShadowLevel.Low, r => lo = r, source);

                host.HoldPause(this, false);
                UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
                GroundShadowView.ForceDisabled = false;
                yield return WaitFrames(2, $"{source}: resume");
            }

            if (thirdPerson)
            {
                modes?.Ask(Cameras.CameraMode.Game);
                yield return WaitFrames(2, $"{source}: game cam restore");
            }

            string shadersJoined = shaderSet.Count > 0 ? string.Join(",", shaderSet) : "none";
            string row = string.Format(CultureInfo.InvariantCulture,
                "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t" +
                "{6}\t{7}\t{8}\t{9}\t{10}\t{11}\t" +
                "{12:F1}\t{13}\t{14}\t" +
                "{15:F1}\t{16:F1}\t{17:F1}\t{18:F3}\t{19:F3}\t{20:F2}\t" +
                "{21:F3}\t{22:F1}\t{23:F3}\t{24:F1}\t{25}\t{26}\t" +
                "{27}\t{28:F0}\t{29}\t{30:F3}\t" +
                "{31}\t" +
                "{32}\t{33}\t{34}\t{35:F1}\t{36:F1}\t{37:F1}\t{38:F1}\t{39:F1}\t" +
                "{40}\t{41}\t{42}\t{43:F1}\t{44:F1}\t{45:F1}\t{46:F1}\t{47:F1}\t" +
                "{48}\t{49}",
                source, map, key, battle ? 1 : 0, ctrl ? 1 : 0, layersOnly ? 1 : 0,
                hasLeader ? leaderSlot.ToString(CultureInfo.InvariantCulture) : "-", hasLeader ? leaderModel : "-",
                activeRends, castingRends, matCasters, shadersJoined,
                camDist, highCasc, lowCasc,
                rawElev, rawBear, camAng, keyLum, ambLum, (colScale.x + colScale.y + colScale.z) / 3f,
                ruleLight.Strength, ShadowRule.Elevation(ruleLight.Travel), curLight.Strength, ShadowRule.Elevation(curLight.Travel),
                kwOn ? 1 : 0, gsActive ? 1 : 0,
                floorShader, floorRecv, floorBlend, floorLumHint,
                hi.OnScreen ? 1 : 0,
                hi.Px4, hi.Px10, hi.Px20, hi.MaxDrop, hi.P90Drop, hi.LitLuma, hi.ShdLuma, hi.ContrastPct,
                lo.Px4, lo.Px10, lo.Px20, lo.MaxDrop, lo.P90Drop, lo.LitLuma, lo.ShdLuma, lo.ContrastPct,
                hi.GsActive ? 1 : 0, lo.GsActive ? 1 : 0);

            _tsvRows.Add(row);
            Log(string.Format(CultureInfo.InvariantCulture,
                "census {0} map={1} {2} (btl={3} ctrl={4} 2d={5}) cast={6}/{7} dist={8:F0}(cH={9},cL={10}) " +
                "rawEl={11:F0} str={12:F2} flr={13}(rcv={14:F0}) " +
                "HI[px4={15} px10={16} drop={17:F1}/{18:F1} lit={19:F0} ctr={20:F1}% gs={21}] " +
                "LO[px4={22} px10={23} drop={24:F1}/{25:F1} lit={26:F0} ctr={27:F1}% gs={28}]",
                source, map, key, battle ? 1 : 0, ctrl ? 1 : 0, layersOnly ? 1 : 0,
                castingRends, activeRends, camDist, highCasc, lowCasc,
                rawElev, curLight.Strength, floorShader, floorRecv,
                hi.Px4, hi.Px10, hi.P90Drop, hi.MaxDrop, hi.LitLuma, hi.ContrastPct, hi.GsActive ? 1 : 0,
                lo.Px4, lo.Px10, lo.P90Drop, lo.MaxDrop, lo.LitLuma, lo.ContrastPct, lo.GsActive ? 1 : 0));
        }

        private static int CascadeIndex(float dist, float maxDist, Vector3 splits, int count)
        {
            if (dist < 0) return -1;
            if (dist > maxDist) return count; // beyond shadow distance!
            float f = dist / Mathf.Max(maxDist, 1f);
            if (count == 2) return f <= splits.x ? 0 : 1;
            if (f <= splits.x) return 0;
            if (f <= splits.y) return 1;
            if (f <= splits.z) return 2;
            return 3;
        }

        private static void InspectFloorUnder(
            IReadOnlyList<ClassicLibrary.Part> parts, Vector3 leaderPos,
            out string shaderName, out float recv, out string blendStr, out float lumHint)
        {
            shaderName = "none";
            recv = -1f;
            blendStr = "none";
            lumHint = -1f;
            float bestScore = float.PositiveInfinity;

            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                var b = r.bounds;
                if (leaderPos.x < b.min.x - 2f || leaderPos.x > b.max.x + 2f) continue;
                if (leaderPos.z < b.min.z - 2f || leaderPos.z > b.max.z + 2f) continue;
                if (b.min.y > leaderPos.y + 4f || b.max.y < leaderPos.y - 16f) continue;
                // Prefer parts whose bounds are flat/floor-like near leaderPos.y
                float dy = Mathf.Abs(Mathf.Clamp(leaderPos.y, b.min.y, b.max.y) - leaderPos.y);
                float area = b.size.x * b.size.z;
                if (area < 4f) continue;
                var mats = r.sharedMaterials;
                for (int mIdx = 0; mIdx < mats.Length; mIdx++)
                {
                    var m = mats[mIdx];
                    if (m == null || m.shader == null) continue;
                    string sn = m.shader.name;
                    if (sn.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    float src = m.HasProperty("_SrcBlend") ? m.GetFloat("_SrcBlend") : -1f;
                    float dst = m.HasProperty("_DstBlend") ? m.GetFloat("_DstBlend") : -1f;
                    bool opaque = Mathf.Approximately(src, 1f) && Mathf.Approximately(dst, 0f);
                    float score = dy + (opaque ? 0f : 50f) + (b.size.y > 40f ? 10f : 0f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        shaderName = sn;
                        recv = m.HasProperty("_ShadowReceive") ? m.GetFloat("_ShadowReceive") : -1f;
                        blendStr = $"{src:F0}/{dst:F0}:q{m.renderQueue}";
                        if (m.HasProperty("_MaterialColour"))
                        {
                            var mc = m.GetVector("_MaterialColour");
                            lumHint = 0.299f * mc.x + 0.587f * mc.y + 0.114f * mc.z;
                        }
                    }
                }
            }
        }

        private IEnumerator MeasureIsolatedShadow(
            Camera cam, Vector3 leaderPos, Vector3 lightTravel, List<Renderer> leaderRenderers,
            ShadowLevel quality, Action<ShadowContrast> done, string source)
        {
            var res = new ShadowContrast();
            if (!ComputeFootRoi(cam, leaderPos, lightTravel, out var rect))
            {
                done(res);
                yield break;
            }
            res.OnScreen = true;

            // 1. Capture WITH leader shadow ON
            UI.OptionsPanel.ApplyShadowsForRun((int)quality);
            GroundShadowView.ForceDisabled = false;
            yield return WaitFrames(4, $"{source}: {quality} on");
            res.GsActive = GroundShadowView.Active;
            yield return new WaitForEndOfFrame();
            var withTex = ReadRect(rect);

            // 2. Capture WITH leader shadow OFF (disable leader casting + ground shadow)
            var savedModes = new ShadowCastingMode[leaderRenderers.Count];
            for (int i = 0; i < leaderRenderers.Count; i++)
            {
                var r = leaderRenderers[i];
                if (r != null) { savedModes[i] = r.shadowCastingMode; r.shadowCastingMode = ShadowCastingMode.Off; }
            }
            GroundShadowView.ForceDisabled = true;
            yield return WaitFrames(4, $"{source}: {quality} off");
            yield return new WaitForEndOfFrame();
            var withoutTex = ReadRect(rect);

            // Restore immediately!
            for (int i = 0; i < leaderRenderers.Count; i++)
            {
                var r = leaderRenderers[i];
                if (r != null) r.shadowCastingMode = savedModes[i];
            }
            GroundShadowView.ForceDisabled = false;

            AnalyzeRoi(withTex, withoutTex, ref res);
            Destroy(withTex);
            Destroy(withoutTex);
            done(res);
        }

        private static bool ComputeFootRoi(Camera cam, Vector3 leaderPos, Vector3 lightTravel, out RectInt rect)
        {
            rect = default;
            Vector3 horiz = new Vector3(lightTravel.x, 0f, lightTravel.z);
            Vector3 throwDir = horiz.sqrMagnitude > 1e-4f ? horiz.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, throwDir).normalized;

            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            int visible = 0;

            float[] along = new[] { -6f, 0f, 8f, 16f, 24f };
            float[] across = new[] { -7f, 0f, 7f };
            float[] heights = new[] { -1.5f, 1.5f };

            for (int a = 0; a < along.Length; a++)
            {
                for (int b = 0; b < across.Length; b++)
                {
                    for (int h = 0; h < heights.Length; h++)
                    {
                        Vector3 wp = leaderPos + throwDir * along[a] + right * across[b] + Vector3.up * heights[h];
                        Vector3 sp = cam.WorldToScreenPoint(wp);
                        if (sp.z <= 0.1f) continue;
                        visible++;
                        if (sp.x < minX) minX = sp.x;
                        if (sp.x > maxX) maxX = sp.x;
                        if (sp.y < minY) minY = sp.y;
                        if (sp.y > maxY) maxY = sp.y;
                    }
                }
            }
            if (visible == 0) return false;
            int pad = 16;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(minX) - pad, 0, Screen.width - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(minY) - pad, 0, Screen.height - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(maxX) + pad, 0, Screen.width);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(maxY) + pad, 0, Screen.height);
            int w = x1 - x0;
            int hh = y1 - y0;
            if (w < 8 || hh < 8) return false;
            rect = new RectInt(x0, y0, w, hh);
            return true;
        }

        private static Texture2D ReadRect(RectInt r)
        {
            var tex = new Texture2D(r.width, r.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0, false);
            tex.Apply(false, false);
            return tex;
        }

        private static void AnalyzeRoi(Texture2D withShadow, Texture2D withoutShadow, ref ShadowContrast res)
        {
            var a = withShadow.GetPixels32();
            var b = withoutShadow.GetPixels32();
            int n = Math.Min(a.Length, b.Length);
            var drops = new List<float>(256);
            var litList = new List<float>(256);
            var shdList = new List<float>(256);
            float maxDrop = 0f;

            for (int i = 0; i < n; i++)
            {
                float lumWith = 0.299f * a[i].r + 0.587f * a[i].g + 0.114f * a[i].b;
                float lumWithout = 0.299f * b[i].r + 0.587f * b[i].g + 0.114f * b[i].b;
                float drop = lumWithout - lumWith;
                if (drop > maxDrop) maxDrop = drop;
                if (drop >= 4f) res.Px4++;
                if (drop >= 10f) res.Px10++;
                if (drop >= 20f) res.Px20++;
                if (drop >= 2f)
                {
                    drops.Add(drop);
                    litList.Add(lumWithout);
                    shdList.Add(lumWith);
                }
            }
            res.MaxDrop = maxDrop;
            if (drops.Count > 0)
            {
                // Find the 90th percentile drop threshold and compute mean lit/shd luma over the shadow core (>= p80)
                var sorted = new float[drops.Count];
                drops.CopyTo(sorted);
                Array.Sort(sorted);
                res.P90Drop = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.90f))];
                float coreThresh = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.75f))];
                double litSum = 0, shdSum = 0;
                int coreCount = 0;
                for (int i = 0; i < drops.Count; i++)
                {
                    if (drops[i] >= coreThresh)
                    {
                        litSum += litList[i];
                        shdSum += shdList[i];
                        coreCount++;
                    }
                }
                if (coreCount > 0)
                {
                    res.LitLuma = (float)(litSum / coreCount);
                    res.ShdLuma = (float)(shdSum / coreCount);
                    res.ContrastPct = res.LitLuma > 1f ? (res.LitLuma - res.ShdLuma) / res.LitLuma * 100f : 0f;
                }
            }
        }

        // ---- Pictures -----------------------------------------------------------------------------------------------

        private IEnumerator CaptureRoomPictures(string tag, string spec, bool bothQualities)
        {
            var s = Host.View.Current;
            if (s == null) yield break;
            string key = ShadowRule.Key(s.World.Level ?? "");
            string safeSpec = spec.Replace(':', '_');
            var modes = Cameras.CameraModes.Instance;

            Host.HoldPause(this, true);
            yield return WaitFrames(2, $"shots {key}: pause");

            // Game camera
            modes?.Ask(Cameras.CameraMode.Game);
            yield return WaitFrames(4, $"shots {key}: game cam");
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
            yield return Seconds(0.4, $"shots {key}: game high");
            yield return SaveFullShot($"{tag}-{key}-{safeSpec}-game-high.png");
            if (bothQualities)
            {
                UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.Low);
                yield return Seconds(0.4, $"shots {key}: game low");
                yield return SaveFullShot($"{tag}-{key}-{safeSpec}-game-low.png");
            }

            // Third person (unpause briefly so CameraModes transitions to Third, then pause for crisp still)
            Host.HoldPause(this, false);
            if (modes != null && s.World.PlayerControl && !s.World.Battle)
            {
                modes.Ask(Cameras.CameraMode.Third);
                yield return Seconds(0.7, $"shots {key}: third person");
                Host.HoldPause(this, true);
                UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
                yield return Seconds(0.4, $"shots {key}: third high");
                yield return SaveFullShot($"{tag}-{key}-{safeSpec}-third-high.png");
                if (bothQualities)
                {
                    UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.Low);
                    yield return Seconds(0.4, $"shots {key}: third low");
                    yield return SaveFullShot($"{tag}-{key}-{safeSpec}-third-low.png");
                }
                Host.HoldPause(this, false);
                modes.Ask(Cameras.CameraMode.Game);
                yield return WaitFrames(3, $"shots {key}: restore game cam");
            }
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
        }

        private IEnumerator SaveFullShot(string filename)
        {
            yield return new WaitForEndOfFrame();
            var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
            shot.Apply(false, false);
            string path = Path.Combine(_dir, filename);
            File.WriteAllBytes(path, shot.EncodeToPNG());
            Destroy(shot);
            Log($"saved {filename} ({Screen.width}x{Screen.height})");
        }

        // ---- Walk clip (standing still + walking, 60 fps) -----------------------------------------------------------

        private void Press(params Key[] keys)
        {
            if (_keys == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>();
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator CaptureWalkClip(int seconds)
        {
            string key = ShadowRule.Key(Host.View.Current?.World.Level ?? "");
            string dir = Path.Combine(_dir, "walk-" + key);
            Directory.CreateDirectory(dir);
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
            var modes = Cameras.CameraModes.Instance;
            modes?.Ask(Cameras.CameraMode.Third);
            yield return Seconds(0.8, "walk: third person");

            var clip = new ClipWriter(dir);
            int frames = 0;

            // Phase 1: 1.5 s standing still
            double standEnd = Time.realtimeSinceStartupAsDouble + 1.5;
            while (Time.realtimeSinceStartupAsDouble < standEnd)
            {
                Press();
                yield return new WaitForEndOfFrame();
                clip.Frame();
                frames++;
                Progress($"walk {key}: standing");
            }

            // Phase 2: walking forward & orbiting gently
            Vector3 last = LeaderPos();
            double moved = Time.realtimeSinceStartupAsDouble;
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            var turn = new[] { Key.UpArrow, Key.LeftArrow, Key.UpArrow, Key.RightArrow };
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                int phase = (int)((end - Time.realtimeSinceStartupAsDouble) / 1.5) % turn.Length;
                Press(Key.UpArrow, turn[phase]);
                if (modes != null) modes.OrbitYaw += 20f * Time.unscaledDeltaTime;
                yield return new WaitForEndOfFrame();
                clip.Frame();
                frames++;
                var here = LeaderPos();
                if ((here - last).sqrMagnitude > 0.25f) { last = here; moved = Time.realtimeSinceStartupAsDouble; }
                if (Time.realtimeSinceStartupAsDouble - moved > 5.0)
                {
                    Press();
                    _failures.Add($"walk in {key}: leader stuck at {here}");
                    break;
                }
                Progress($"walk {key}: walking");
            }
            Press();
            modes?.Ask(Cameras.CameraMode.Game);
            yield return clip.Drain();
            Log($"walk {key}: {frames} frames in {dir} (60 fps cap)");
        }

        private static Vector3 LeaderPos()
        {
            foreach (var a in GameHost.Instance!.View.Actors())
                if (a.Actor.Player) return a.Root.Origin;
            return Vector3.zero;
        }

        // ---- Cost (frame work: main_work, render_thread, gpu, frame_gap: mean/p95/p99) ------------------------------

        private IEnumerator MeasureCost(int seconds, string label)
        {
            string key = ShadowRule.Key(Host.View.Current?.World.Level ?? "");
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Host.HoldPause(this, true);

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            var lines = new List<string>();
            foreach (var q in new[] { ShadowLevel.Off, ShadowLevel.Low, ShadowLevel.High, ShadowLevel.Off })
            {
                UI.OptionsPanel.ApplyShadowsForRun((int)q);
                yield return Seconds(1.2, $"cost {key} {q}: warm");

                var mainWork = new List<double>(4096);
                var renderMs = new List<double>(4096);
                var gpuMs = new List<double>(4096);
                var frameGap = new List<double>(4096);

                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    frameGap.Add(Time.unscaledDeltaTime * 1000.0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double main = recMain.LastValue * 1e-6;
                        double wp = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double wf = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainWork.Add(Math.Max(0.0, main - wp - wf));
                    }
                    if (recRender.Valid && recRender.LastValue > 0) renderMs.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpuMs.Add(recGpu.LastValue * 1e-6);
                    Progress($"cost {key} {q}");
                }

                Stats(mainWork, out double mMean, out double mP95, out double mP99);
                Stats(renderMs, out double rMean, out double rP95, out double rP99);
                Stats(gpuMs, out double gMean, out double gP95, out double gP99);
                Stats(frameGap, out double fMean, out double fP95, out double fP99);

                string line = string.Format(CultureInfo.InvariantCulture,
                    "cost room={0}({1}) quality={2} frames={3} {4}x{5} gs={6} " +
                    "main_work={7:F3}/{8:F3}/{9:F3}ms render={10:F3}/{11:F3}/{12:F3}ms gpu={13:F3}/{14:F3}/{15:F3}ms gap={16:F3}/{17:F3}/{18:F3}ms",
                    key, label, q, frameGap.Count, Screen.width, Screen.height, GroundShadowView.Active ? 1 : 0,
                    mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99, fMean, fP95, fP99);
                lines.Add(line);
                Log(line);
            }

            Host.HoldPause(this, false);
            Application.targetFrameRate = 60;
            File.WriteAllLines(Path.Combine(_dir, $"cost-{key}-{label}.txt"), lines);
        }

        private static void Stats(List<double> values, out double mean, out double p95, out double p99)
        {
            if (values.Count == 0) { mean = p95 = p99 = -1; return; }
            values.Sort();
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            mean = sum / values.Count;
            p95 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(values.Count * 0.95) - 1)];
            p99 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(values.Count * 0.99) - 1)];
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            GameHost.Instance?.HoldPause(this, false);
            Cameras.CameraModes.Instance?.Ask(Cameras.CameraMode.Game);
            GroundShadowView.ForceDisabled = false;
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-char-shadows: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.2f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private sealed class ClipWriter
        {
            private readonly string _dir;
            private int _frame, _pending;
            public ClipWriter(string dir) { _dir = dir; }
            public void Frame()
            {
                if (_pending > 24) return;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, $"{_frame++:0000}.jpg");
                System.Threading.Interlocked.Increment(ref _pending);
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _pending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                    });
                });
            }
            public IEnumerator Drain()
            {
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < end) yield return null;
            }
        }
    }
}
