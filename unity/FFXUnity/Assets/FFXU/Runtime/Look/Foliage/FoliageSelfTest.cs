#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Unity.Profiling;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks.Flora;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// Lane R6's player check (<c>--selftest-foliage=DIR</c>, with <c>--devsave=N</c>; a dev build's): in each room it
    /// reaches, pictures of the classic look and the foliage look from the same held frame, then optionally a clip of
    /// the wind while the leader walks, and the cost (the foliage on against off, by turns, uncapped).
    /// <list type="bullet">
    /// <item><c>--foliage-walk=20,41</c>: rooms to walk to first, by map number, one after the other (a picture set in
    /// each, and in the room the save starts in); <c>17/83</c> names alternatives when the story picks the room.</item>
    /// <item><c>--foliage-clip=S</c>: S seconds of every frame at a 60 fps cap while walking, in the last room
    /// (<c>clip/0000.jpg</c>...; <c>ffmpeg -framerate 60</c>).</item>
    /// <item><c>--foliage-cost=S</c>: S seconds a phase, foliage off/on/off/on, standing still; GPU and frame time.</item>
    /// <item><c>--foliage-distance-ab=S</c> (lane B141): each room's fade distances at 1x and 2x: held pictures, then S s of
    /// each, two rounds (main-thread work, render thread, GPU). <c>--foliage-distance-scale=F</c> sets the scale for a run.</item>
    /// <item><c>--foliage-turn=DEG</c>: turns the third-person camera this far round the leader for the pictures.</item>
    /// <item><c>--foliage-cam=@tag:...</c> (lane B401): a view whose eye and target are offsets from the party leader.</item>
    /// <item><c>--foliage-cam-clip=S</c> (lane B548): S seconds of each <c>--foliage-cam</c> view at 60 fps, game running.</item>
    /// <item><c>--foliage-view-cost=S</c> (lane grass-cull): the cost by view, along the planted ground, away from it and
    /// from the game's camera, with ambient occlusion on and off: held pictures at one fixed wind clock, then S s of
    /// each, two rounds (main-thread work, render thread, GPU).</item>
    /// </list>
    /// Fails when the rules find no plant in a Besaid room, or a picture pair of a planted room (5+ plant parts or
    /// grass) does not differ. A walk that does not move for 5 s fails at once (RULES: checks that walk stop when stuck).
    /// </summary>
    internal sealed class FoliageSelfTest : MonoBehaviour
    {
        internal static bool Wanted => BuildFlavor.IsDev && GameSettings.Arg("selftest-foliage") is { Length: > 0 };

        private string _dir = "";
        private readonly StringBuilder _report = new();
        private bool _started;

        private void Start()
        {
            _dir = Path.GetFullPath(Path.Combine(Paths.Data, GameSettings.Arg("selftest-foliage")!));
            Directory.CreateDirectory(_dir);
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host || FoliageRuntime.Instance == null) return;
            _started = true;
            StartCoroutine(Run(host, FoliageRuntime.Instance));
        }

        // lane B295: --foliage-any-state takes rooms the game enters in a cutscene (no control), from its own camera
        private static readonly bool AnyState = GameSettings.Flag("foliage-any-state");
        private static bool Settled(GameHost host, bool requireControl = true) => host.View.Current is { } s
            && WarpWait.IsReady(host, s.World.Map, requireControl: requireControl && !AnyState)
            && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance is { ModelsPending: 0 };

        private double _deadline = double.MaxValue;
        private bool Late() => Time.realtimeSinceStartupAsDouble > _deadline;

        private IEnumerator Run(GameHost host, FoliageRuntime foliage)
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            if (GameSettings.Int("foliage-room-clip", 0) is int roomClip && roomClip > 0)
            {
                bool clipOk = false;
                yield return RoomChangeClip(host, foliage, roomClip, Late, r => clipOk = r);
                Finish(clipOk, clipOk ? "room-change clip taken" : "see the report");
                yield break;
            }
            if (GameSettings.Int("foliage-path-leak", 0) is int leakJumps && leakJumps > 0)
            {
                bool leakOk = false;
                yield return PathLeakCheck(host, foliage, leakJumps, Late, r => leakOk = r);
                Finish(leakOk, leakOk ? "path RT leak & F7 check passed" : "see the report");
                yield break;
            }
            if (GameSettings.Flag("foliage-return-check"))
            {
                bool retOk = false;
                yield return BattleReturnCheck(host, foliage, Late, r => retOk = r);
                Finish(retOk, retOk ? "battle return flora preserved" : "see the report");
                yield break;
            }
            if (GameSettings.Flag("foliage-cutscene-check"))
            {
                bool cutOk = false;
                yield return CutsceneCheck(host, foliage, Late, r => cutOk = r);
                Finish(cutOk, cutOk ? "cutscene flora drawn and preserved" : "see the report");
                yield break;
            }
            if (GameSettings.Arg("foliage-after-battle") is { Length: > 0 } afterBattleArg || GameSettings.Flag("foliage-after-battle"))
            {
                string modesSpec = GameSettings.Arg("foliage-after-battle") ?? "win";
                bool abOk = false;
                yield return AfterBattleCheck(host, foliage, modesSpec, Late, r => abOk = r);
                Finish(abOk, abOk ? "foliage preserved across battle returns" : "see the report");
                yield break;
            }
            bool ok = true;
            // a step may name several maps (/) when the story picks the room: 17/83 from the lodge
            var rooms = new List<List<int>>();
            foreach (var word in (GameSettings.Arg("foliage-walk") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var alternatives = new List<int>();
                foreach (var part in word.Split('/'))
                    if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)) alternatives.Add(map);
                if (alternatives.Count > 0) rooms.Add(alternatives);
            }
            var walker = RoomAnimTest.Walker(gameObject);
            bool jumped = false;
            // Lane B113: optional direct map jump (--foliage-jump=MAP[,ENTRANCE]) once the initial save settles,
            // matching MapSelfTest's --map-jump so checks can reach any room (cloisters, temples, squares) cleanly.
            if (GameSettings.Arg("foliage-jump") is { Length: > 0 } jumpSpec)
            {
                while (!Late() && (!Settled(host) || !foliage.Ready)) yield return null;
                if (Late()) { Finish(false, $"timed out before jump ({Where(host)})"); yield break; }
                // Wait for RoomLoadHold to release and the room's first field updates to run so the jump isn't dropped
                long u0 = host.View.Current?.Update ?? 0;
                while (!Late() && (host.View.Current?.Update ?? 0) < u0 + 6) yield return null;
                var jParts = jumpSpec.Split(',');
                int targetMap = 0, entrance = 0;
                bool okMap = ParseMapNum(jParts[0], out targetMap);
                bool okEnt = jParts.Length < 2 || ParseMapNum(jParts[1], out entrance);
                if (!okMap || !okEnt) { Finish(false, "--foliage-jump takes MAP[,ENTRANCE]"); yield break; }
                double jumpReadyLimit = Time.realtimeSinceStartupAsDouble + 12.0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < jumpReadyLimit
                    && host.Game!.MapJumpRefusal(targetMap, entrance) != null)
                    yield return null;
                if (!host.Game!.RequestMapJump(targetMap, entrance))
                { Finish(false, $"jump to map 0x{targetMap:x} refused: {host.Game.LastError}"); yield break; }
                // B309 review: control as before where the room gives it (Settled used to ask for it), else the grace
                var jumpGate = new WarpWait.ControlOrGrace();
                while (!Late() && !(jumpGate.Step(host, targetMap, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 })) yield return null;
                if (Late()) { Finish(false, $"timed out waiting for map 0x{targetMap:x} ({Where(host)})"); yield break; }
                jumped = true;
            }
            int step = 0;
            while (true)
            {
                while (!Late() && !Settled(host, requireControl: rooms.Count > 0 || !jumped)) yield return null;
                if (Late()) { Finish(false, $"timed out before the room settled ({Where(host)})"); yield break; }
                // the room's people and props, and the foliage's set-up
                while (!Late() && !foliage.Ready) yield return null;
                if (Late()) { Finish(false, $"timed out waiting for foliage ready ({Where(host)})"); yield break; }
                double settle = Time.realtimeSinceStartupAsDouble + 3;
                while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
                bool r12 = GameSettings.Flag("foliage-r12");
                if (r12 && step == 0) yield return ProbeReadbackCheck();
                string room = StateView3D.Instance!.MapLevel.Trim('/').Replace('/', '-');
                bool besaid = room.Contains("bsil") || room.Contains("bsvr");
                _report.AppendLine(
                    FormattableString.Invariant($"{room} ({foliage.RoomBiome}): {foliage.Plants} plant part(s), {foliage.PlantTriangles} triangles [{foliage.Census}], ")
                    + FormattableString.Invariant($"{foliage.GroundParts} grassy ground part(s), {foliage.Blades} blade(s), ")
                    + FormattableString.Invariant($"flora [cover {foliage.CoverCount} ({foliage.CoverFerns}f/{foliage.CoverTallTufts}t/{foliage.CoverClovers}c), moss {foliage.MossMaterials}m ({foliage.SandMossRefused} sand refused), desert {foliage.RoomDesert} (sand {foliage.RoomSandGroundShare:F2}), sea {(foliage.SeaFloraRefused ? "refused" : "allowed")}, bushes {foliage.BushCount} ({foliage.BushFerns}f/{foliage.BushGrassClumps}g), underwater {foliage.UnderwaterCount}, detail {foliage.DetailCount} ({foliage.DetailFlowers}fl/{foliage.DetailSeedHeads}sd), crystal {foliage.CrystalCount} ({foliage.CrystalCountOf(FloraMacalania.Cover)}c/{foliage.CrystalCountOf(FloraMacalania.Spray)}s/{foliage.CrystalCountOf(FloraMacalania.Flower)}f/{foliage.CrystalCountOf(FloraMacalania.Shard)}sh/{foliage.CrystalCountOf(FloraMacalania.Mote)}m), lake {foliage.LakeMaterials}m, passFrames {foliage.FloraPassFrames}], ")
                    + FormattableString.Invariant($"r12 [wind {foliage.AreaWind.Preset} ({foliage.WindStrength:F2}/fl {foliage.WindFlutter:F2}/sp {foliage.WindSpeed:F2}), ")
                    + FormattableString.Invariant($"path {foliage.PathMaterials}m ({foliage.PavedStoneMaterials}s/{foliage.OvergrownPathMaterials}o, {foliage.PathUniqueBaked} baked, scale {foliage.PathMeanReliefScale:F2}/{foliage.PathMaxReliefScale:F2}, indoor {foliage.RoomIndoorFactor:F2} [sky={foliage.RoomHasSky}, ceil={foliage.RoomCeilingCoverage:F2}], bake {foliage.PathBakeMs:F1}ms), ")
                    + FormattableString.Invariant($"joints {foliage.JointPlantCount} ({foliage.JointTuftCount}t/{foliage.JointMossCount}m/{foliage.JointFernCount}f, worker {foliage.JointPlantsComputeMs:F2}ms, up {foliage.JointPlantsBuildMs:F2}ms), ")
                    + FormattableString.Invariant($"vines {foliage.VineCount} ({foliage.HangingVineCount}h/{foliage.CatenaryVineCount}c/{foliage.ClimbingVineCount}cl, {foliage.VineTriangles}t, up {foliage.VinesBuildMs:F2}ms)], ")
                    + FormattableString.Invariant($"water {(foliage.WaterLevel is { } w ? w.ToString("F1", CultureInfo.InvariantCulture) : "none")}, ")
                    + FormattableString.Invariant($"set up {foliage.SetupMs:F1} ms (max {foliage.MaxSetupFrameMs:F1} ms/f over {foliage.SetupFrames}f, arrival {foliage.ArrivalMs:F1} ms), ")
                    + FormattableString.Invariant($"pop-in {foliage.UncoveredFramesBeforeReveal}f uncovered before the reveal (hold {foliage.LastRevealHoldMs:F0} ms)"));
                if (GameSettings.Flag("foliage-audit")) _report.Append(foliage.AuditSummary());
                // lane B141 (--foliage-popin-check): a planted room must not be seen before its foliage is revealed
                if (GameSettings.Flag("foliage-popin-check") && foliage.UncoveredFramesBeforeReveal > 0 && PlantedRoom(foliage))
                { ok = false; _report.AppendLine($"  FAIL: {room} showed {foliage.UncoveredFramesBeforeReveal} frame(s) before its foliage was revealed"); }
                if (besaid && foliage.Plants == 0) { ok = false; _report.AppendLine($"  FAIL: no plant recognised in {room}"); }
                if (besaid && foliage.Plants >= 5 && foliage.MossMaterials == 0) { ok = false; _report.AppendLine($"  FAIL: no moss material in {room}"); }
                if (foliage.WaterLevel != null && room.Contains("bsil0") && (room.EndsWith("bsil00") || room.EndsWith("bsil03")) && foliage.UnderwaterCount == 0)
                { ok = false; _report.AppendLine($"  FAIL: no generated underwater flora in {room}"); }
                if (foliage.Blades > 0 && foliage.CoverCount == 0) { ok = false; _report.AppendLine($"  FAIL: no ground cover in grassy room {room}"); }
                if (foliage.CoverCount + foliage.BushCount + foliage.UnderwaterCount + foliage.DetailCount + foliage.VineCount + foliage.JointPlantCount + foliage.CrystalCount > 0 && foliage.FloraPassFrames == 0)
                { ok = false; _report.AppendLine($"  FAIL: flora instanced pass did not draw in {room}"); }
                if (GameSettings.Flag("foliage-legacy-alpha-cut")) DisableBlendedAlphaCut();
                yield return Pictures(host, foliage, $"{step:00}-{room}", r => ok &= r);
                if (GameSettings.Arg("foliage-cam") is { Length: > 0 } customCam)
                    yield return CustomViews(host, foliage, $"{step:00}-{room}", customCam);
                if (GameSettings.Int("foliage-distance-ab", 0) is int abSeconds && abSeconds > 0)
                    yield return DistanceAB(host, foliage, $"{step:00}-{room}", abSeconds);
                if (GameSettings.Int("foliage-view-cost", 0) is int viewSeconds && viewSeconds > 0)
                    yield return ViewCost(host, foliage, $"{step:00}-{room}", viewSeconds);
                if (!GameSettings.Flag("foliage-no-views") && (foliage.Plants >= 5 || foliage.Blades > 0 || foliage.VineCount > 0 || foliage.JointPlantCount > 0))
                    yield return Views(host, foliage, $"{step:00}-{room}");
                if (step >= rooms.Count) break;
                yield return walker.Walk(host, rooms[step], Late);
                // the lodge's door is a narrow walk: one more try from where it stopped (a stuck walk still fails)
                if (walker.Error != null && !Late())
                {
                    _report.AppendLine($"  walk to map {string.Join("/", rooms[step])}: tried again after: {walker.Error}");
                    yield return walker.Walk(host, rooms[step], Late);
                }
                if (walker.Error != null) { Finish(false, $"the walk to map {string.Join("/", rooms[step])} stopped: {walker.Error}"); yield break; }
                step++;
            }
            if (GameSettings.Int("foliage-clip", 0) is int clip && clip > 0) yield return Clip(host, walker, clip, Late);
            if (GameSettings.Int("foliage-orbit-clip", 0) is int orbitClip && orbitClip > 0) yield return OrbitClip(host, orbitClip, Late);
            if (GameSettings.Int("foliage-cost", 0) is int cost && cost > 0) yield return Cost(host, foliage, cost);
            Finish(ok, ok ? "pictures taken" : "see the report");
        }

        private static void DisableBlendedAlphaCut()
        {
            int n = 0;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null) continue;
                string s = m.shader.name;
                if (s != "FFXU/Classic/Map" && s != "FFXU/Foliage/Map") continue;
                if (m.HasProperty("_DstBlend") && m.GetFloat("_DstBlend") > .5f && m.IsKeywordEnabled("FFX_ALPHA_TEST"))
                {
                    m.DisableKeyword("FFX_ALPHA_TEST");
                    n++;
                }
            }
            Debug.Log($"ffx foliage check: --foliage-legacy-alpha-cut disabled FFX_ALPHA_TEST on {n} blended map/foliage material(s)");
        }

        private IEnumerator ProbeReadbackCheck()
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var px = new Color32[16];
            for (int y = 0; y < 4; y++)
            {
                byte v = (byte)(y >= 2 ? 255 : 0);
                for (int x = 0; x < 4; x++) px[y * 4 + x] = new Color32(v, v, v, 255);
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            var rt = new RenderTexture(4, 4, 0, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm);
            rt.Create();
            var prev = RenderTexture.active;
            Graphics.Blit(tex, rt);
            var read = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            RenderTexture.active = rt;
            read.ReadPixels(new Rect(0, 0, 4, 4), 0, 0, false);
            RenderTexture.active = prev;
            var rpx = read.GetPixels32();
            int asyncR0 = -1, asyncR3 = -1;
            bool done = false;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
                {
                    if (!req.hasError)
                    {
                        var d = req.GetData<Color32>();
                        if (d.Length >= 16) { asyncR0 = d[0].r; asyncR3 = d[12].r; }
                    }
                    done = true;
                });
                double end = Time.realtimeSinceStartupAsDouble + 2.0;
                while (!done && Time.realtimeSinceStartupAsDouble < end) yield return null;
            }
            _report.AppendLine($"  r12 probe-ycheck: uvStartsAtTop={SystemInfo.graphicsUVStartsAtTop} asyncRow0={asyncR0} asyncRow3={asyncR3} readPxRow0={rpx[0].r} readPxRow3={rpx[12].r}");
            rt.Release(); Destroy(rt); Destroy(tex); Destroy(read);
        }

        private static void FlipRows(byte[] data, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(data, top * stride, row, 0, stride);
                Buffer.BlockCopy(data, bottom * stride, data, top * stride, stride);
                Buffer.BlockCopy(row, 0, data, bottom * stride, stride);
            }
        }

        /// <summary>The room has foliage of any layer to reveal (lane B141's pop-in check counts only these).</summary>
        private static bool PlantedRoom(FoliageRuntime f) => f.Plants > 0 || f.Blades > 0 || f.CoverCount > 0 || f.BushCount > 0
            || f.UnderwaterCount > 0 || f.DetailCount > 0 || f.VineCount > 0 || f.JointPlantCount > 0 || f.CrystalCount > 0;

        private static bool ParseMapNum(string text, out int value) =>
            text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
                : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static string Where(GameHost host) => host.View.Current is { } s
            ? $"map 0x{s.World.Map:x} {s.World.Level} control {s.World.PlayerControl}" : "no snapshot";

        /// <summary>The same held frame three ways: the game's own look, the foliage look still, and the foliage moving.</summary>
        private IEnumerator Pictures(GameHost host, FoliageRuntime foliage, string name, Action<bool> verdict)
        {
            var turn = GameSettings.Arg("foliage-turn");
            Cameras.CameraModes? modes = Cameras.CameraModes.Instance;
            if (turn != null && modes != null && float.TryParse(turn, NumberStyles.Float, CultureInfo.InvariantCulture, out float yaw))
            {
                modes.Ask(Cameras.CameraMode.Third);
                for (int i = 0; i < 20; i++) yield return null;
                modes.OrbitYaw += yaw;
                for (int i = 0; i < 20; i++) yield return null;
            }
            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            for (int i = 0; i < 4; i++) yield return null;
            LogCamera(host, name);
            foliage.Apply(false, false, false);
            yield return null;
            Texture2D? classic = null, look = null, beforeR12 = null, pathOnly = null;
            yield return Shot(Path.Combine(_dir, name + "-classic.png"), t => classic = t);
            if (GameSettings.Flag("foliage-r12"))
            {
                foliage.Apply(true, false, false);
                yield return null;
                yield return Shot(Path.Combine(_dir, name + "-before-r12.png"), t => beforeR12 = t);
                foliage.Apply(true, true, false);
                yield return null;
                yield return Shot(Path.Combine(_dir, name + "-path-only.png"), t => pathOnly = t);
                foliage.Apply(true, true, true);
                yield return null;
                yield return Shot(Path.Combine(_dir, name + "-after-r12.png"), t => look = t);
            }
            else
            {
                // the game's own plants upgraded, without the generated grass, then with it
                bool grass = foliage.GrassOn;
                foliage.Apply(true);
                foliage.GrassOn = false;
                yield return null;
                yield return Shot(Path.Combine(_dir, name + "-plants.png"), t => Destroy(t));
                foliage.GrassOn = grass;
                yield return null;
                yield return Shot(Path.Combine(_dir, name + "-foliage.png"), t => look = t);
            }
            long differ = DiffPixels(classic, look);
            if (beforeR12 != null && look != null)
            {
                long r12Diff = DiffPixels(beforeR12, look);
                long pathDiff = DiffPixels(beforeR12, pathOnly);
                _report.AppendLine($"  {name}: {r12Diff} pixel(s) differ after-r12 vs before-r12 ({pathDiff} from path detail alone)");
            }
            if (classic != null) Destroy(classic);
            if (beforeR12 != null) Destroy(beforeR12);
            if (pathOnly != null) Destroy(pathOnly);
            if (look != null) Destroy(look);
            _report.AppendLine($"  {name}: {differ} pixel(s) differ between the classic and the foliage look");
            // a room with a stray plant or two (or a town room with only distant palm crowns) may show none in view
            // R12's paving and vines may lie out of view (a hut's one stone floor behind the camera): noted, not failed
            bool expected = foliage.IsNaturalRoom && (foliage.Plants >= 5 || foliage.Blades > 0);
            if (!expected && differ <= 200) _report.AppendLine("  (town room or too few plants here to expect a difference in view)");
            if (!expected && differ <= 200 && (foliage.PathMaterials > 0 || foliage.VineCount > 0))
                _report.AppendLine("  (R12 paving or vines here, none in view)");
            verdict(differ > 200 || !expected);
            GameStateView.Frozen = false;
            host.HoldPause(this, false);
            if (turn != null && modes != null) modes.Ask(Cameras.CameraMode.Game);
            for (int i = 0; i < 10; i++) yield return null;
        }

        /// <summary>
        /// Lane B550: the camera the pictures are taken from, in the report and the log, so a custom view
        /// (<c>--foliage-cam</c>) can match the game's shot: the drawn camera in scene space (its eye, a point 100 units
        /// ahead, its vertical field of view; the form <c>--foliage-cam</c> takes) and the game's camera channel in field space.
        /// </summary>
        private void LogCamera(GameHost host, string name)
        {
            var drawn = StateView3D.ClassicCamera;
            if (drawn == null) return;
            var t = drawn.transform;
            var at = t.position + t.forward * 100f;
            string line = FormattableString.Invariant(
                $"  {name}: camera {t.position.x:F1},{t.position.y:F1},{t.position.z:F1},{at.x:F1},{at.y:F1},{at.z:F1},{drawn.fieldOfView:F1}");
            if (host.View.Current?.Camera is { } cam)
                line += FormattableString.Invariant(
                    $" (game channel eye {cam.Eye.x:F1},{cam.Eye.y:F1},{cam.Eye.z:F1} target {cam.Target.x:F1},{cam.Target.y:F1},{cam.Target.z:F1} fov {cam.FovY * Mathf.Rad2Deg:F1})");
            _report.AppendLine(line);
            Debug.Log("ffx foliage check:" + line);
        }

        /// <summary>Pixels that are not exactly the same; -1 when a picture is missing.</summary>
        private static long Unequal(Texture2D? first, Texture2D? second)
        {
            if (first == null || second == null) return -1;
            var a = first.GetPixels32(); var b = second.GetPixels32();
            if (a.Length != b.Length) return -1;
            long differ = 0;
            for (int i = 0; i < a.Length; i++) if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b) differ++;
            return differ;
        }

        private static long DiffPixels(Texture2D? first, Texture2D? second)
        {
            if (first == null || second == null) return 0;
            var a = first.GetPixels32(); var b = second.GetPixels32();
            long differ = 0;
            for (int i = 0; i < a.Length && i < b.Length; i++)
                if (Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b) > 12) differ++;
            return differ;
        }

        private static IEnumerator Shot(string path, Action<Texture2D> done)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(texture.GetPixels32());
            rgb.Apply();
            Destroy(texture);
            // a failed write must not end the coroutine with the game held: the check goes on and says so
            try
            {
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx foliage check: picture {path}");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"ffx foliage check: picture {path} not written: {e.Message}");
            }
            done(rgb);
        }

        // ---- views that look at the plants -----------------------------------------------------------------------------

        /// <summary>
        /// Lane B100: captures named custom camera views (<c>--foliage-cam=tag:ex,ey,ez,tx,ty,tz[,fov];...</c>) in both
        /// true Classic (<see cref="LiveLook"/>) and Remastered looks from the exact same held frame.
        /// </summary>
        private IEnumerator CustomViews(GameHost host, FoliageRuntime foliage, string prefix, string spec)
        {
            var holder = gameObject.GetComponent<FoliageViewCamera>() ?? gameObject.AddComponent<FoliageViewCamera>();
            int idx = 0;
            foreach (var raw in spec.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string tag = $"cam{++idx}";
                string nums = raw;
                int colon = raw.IndexOf(':');
                if (colon > 0) { tag = raw.Substring(0, colon).Trim(); nums = raw.Substring(colon + 1); }
                var parts = nums.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 6) continue;
                if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float ex)
                    || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ey)
                    || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float ez)
                    || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)
                    || !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty)
                    || !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float tz))
                    continue;
                float fov = 45f;
                if (parts.Length >= 7) float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out fov);
                var eye = new Vector3(ex, ey, ez);
                var target = new Vector3(tx, ty, tz);
                // lane B401: a tag starting with @ places the view from the party leader (eye and target are offsets)
                if (tag.StartsWith("@", StringComparison.Ordinal))
                {
                    tag = tag.Substring(1);
                    if (Player(host) is not { } at) { _report.AppendLine($"  view {tag}: no party leader to place it from"); continue; }
                    eye += at; target += at;
                    _report.AppendLine(FormattableString.Invariant($"  view {tag}: leader at ({at.x:F1}, {at.y:F1}, {at.z:F1})"));
                }
                holder.Hold = new FoliageView { Name = tag, Eye = eye, Target = target, Fov = fov };
                for (int i = 0; i < 6; i++) yield return null;
                string shot = $"{prefix}-{tag}";
                host.HoldPause(this, true);
                GameStateView.Frozen = true;
                for (int i = 0; i < 4; i++) yield return null;
                bool wasClassic = LiveLook.Classic;
                if (!LiveLook.Pinned) LiveLook.Set(true, "foliage-cam");
                foliage.Apply(false);
                for (int i = 0; i < 3; i++) yield return null;
                yield return Shot(Path.Combine(_dir, shot + "-classic.png"), t => Destroy(t));
                if (!LiveLook.Pinned) LiveLook.Set(false, "foliage-cam");
                foliage.Apply(true);
                for (int i = 0; i < 3; i++) yield return null;
                yield return Shot(Path.Combine(_dir, shot + "-remastered.png"), t => Destroy(t));
                if (!LiveLook.Pinned && LiveLook.Classic != wasClassic) LiveLook.Set(wasClassic, "foliage-cam");
                GameStateView.Frozen = false;
                host.HoldPause(this, false);
                for (int i = 0; i < 4; i++) yield return null;
                // lane B548: --foliage-cam-clip=S records S seconds of the view at 60 fps with the game running (the wind)
                if (GameSettings.Int("foliage-cam-clip", 0) is int camClip && camClip > 0)
                    yield return Record(host, shot + "-clip", camClip, false, Late);
            }
            holder.Hold = null;
        }

        private RoomColliders? _room;

        /// <summary>
        /// The same three pictures from views that frame the room's plants (<see cref="FoliageViews"/>): the densest
        /// plants above the water, the densest under it, the densest generated grass; then, with
        /// <c>--foliage-view-clip=S</c>, S seconds of each view at 60 fps with the game running (the wind and the current).
        /// </summary>
        private IEnumerator Views(GameHost host, FoliageRuntime foliage, string name)
        {
            var holder = gameObject.GetComponent<FoliageViewCamera>() ?? gameObject.AddComponent<FoliageViewCamera>();
            _room ??= new RoomColliders();
            double until = Time.realtimeSinceStartupAsDouble + 20;
            while (!_room.Ready && Time.realtimeSinceStartupAsDouble < until) { _room.Tick(StateView3D.Instance); yield return null; }
            if (!_room.Ready) { _report.AppendLine($"  {name}: no views (the room's colliders did not bake)"); yield break; }
            while (foliage.Floor == null && Time.realtimeSinceStartupAsDouble < until) yield return null;
            var all = new List<Vector3>();
            foliage.PlantPoints(all);
            float? water = foliage.WaterLevel;
            var above = new List<Vector3>();
            var under = new List<Vector3>();
            foreach (var p in all) (foliage.UnderWater(p) ? under : above).Add(p);
            var views = new List<(FoliageView View, float? Below)>();
            void Add(string tag, IReadOnlyList<Vector3> points, float cell, float pitch, float? below)
            {
                if (points.Count < 12 || !FoliageViews.Densest(points, cell, out var middle, out float radius)) return;
                float distance = Mathf.Clamp(radius * 2.6f, 35, 260);
                if (FoliageViews.Aim(_room!, middle, distance, pitch, below, foliage.Floor, out var eye))
                    views.Add((new FoliageView { Name = tag, Eye = eye, Target = middle, Fov = 50 }, below));
                else _report.AppendLine($"  {name}-{tag}: no clear view of the cluster at {middle:F0}");
            }
            bool r12 = GameSettings.Flag("foliage-r12");
            if (r12)
            {
                Add("paving", foliage.JointPlantPoints, 35, 34, null);
                Add("vines", foliage.VinePoints, 55, 12, null);
                Add("plants", above, 60, 18, null);
            }
            else
            {
                Add("plants", above, 60, 18, null);
                if (water is { } level) Add("underwater", under, 60, 10, level);
                Add("grass", foliage.GrassPoints, 50, 22, null);
            }
            int clip = GameSettings.Int("foliage-view-clip", 0);
            foreach (var (view, _) in views)
            {
                holder.Hold = view;
                for (int i = 0; i < 6; i++) yield return null;
                string shot = $"{name}-{view.Name}";
                _report.AppendLine(FormattableString.Invariant($"  {shot}: eye {view.Eye:F0} looking at {view.Target:F0}"));
                host.HoldPause(this, true);
                GameStateView.Frozen = true;
                for (int i = 0; i < 4; i++) yield return null;
                foliage.Apply(false, false, false);
                yield return null;
                Texture2D? viewClassic = null;
                yield return Shot(Path.Combine(_dir, shot + "-classic.png"), t => viewClassic = t);
                bool grass = foliage.GrassOn;
                bool wCov = foliage.CoverOn, wMos = foliage.MossOn, wBus = foliage.BushesOn, wUnd = foliage.UnderwaterOn, wDet = foliage.DetailOn;
                if (r12)
                {
                    foliage.Apply(true, false, false);
                    yield return null;
                    yield return Shot(Path.Combine(_dir, shot + "-before-r12.png"), t => Destroy(t));
                    foliage.Apply(true, true, true);
                    yield return null;
                    yield return Shot(Path.Combine(_dir, shot + "-after-r12.png"), t => Destroy(t));
                }
                else
                {
                    // R6 baseline: game's plants + generated grass, without R9's new flora layers
                    foliage.GrassOn = grass;
                    foliage.SetFloraLayers(false, false, false, false, false);
                    foliage.Apply(true);
                    yield return null;
                    yield return Shot(Path.Combine(_dir, shot + "-r6.png"), t => Destroy(t));
                    // Full R9 flora look
                    foliage.SetFloraLayers(wCov, wMos, wBus, wUnd, wDet);
                    foliage.Apply(true);
                    yield return null;
                    yield return Shot(Path.Combine(_dir, shot + "-foliage.png"), t => Destroy(t));
                }
                if (GameSettings.Flag("foliage-audit") && viewClassic != null)
                    yield return AuditView(foliage, shot, viewClassic);
                if (viewClassic != null) Destroy(viewClassic);
                GameStateView.Frozen = false;
                host.HoldPause(this, false);
                if (clip > 0) yield return Record(host, shot + "-clip", clip, false, Late);
                int auditClip = GameSettings.Int("foliage-audit-clip", 0);
                if (auditClip > 0 && GameSettings.Flag("foliage-audit"))
                {
                    // isolated motion clips: wind-only on above-water plants, current-only on underwater
                    bool isUnder = view.Name == "underwater";
                    if (view.Name == "plants" || isUnder)
                    {
                        foliage.GrassOn = false;
                        foliage.WindScale = isUnder ? 0 : 1;
                        foliage.CurrentScale = isUnder ? 1 : 0;
                        foliage.TranslucencyScale = 0;
                        foliage.VariationScale = 0;
                        yield return null;
                        yield return Record(host, shot + (isUnder ? "-current-only-clip" : "-wind-only-clip"), auditClip, false, Late);
                        foliage.WindScale = foliage.CurrentScale = foliage.TranslucencyScale = foliage.VariationScale = 1;
                        foliage.GrassOn = grass;
                    }
                }
            }
            holder.Hold = null;
            _room.Clear();
            for (int i = 0; i < 4; i++) yield return null;
        }

        // ---- the clip --------------------------------------------------------------------------------------------------

        private readonly System.Collections.Concurrent.ConcurrentQueue<(string Path, byte[] Data, int W, int H)> _pictures = new();
        private int _pending;

        /// <summary>Every frame at a 60 fps cap for <paramref name="seconds"/>, while the leader walks back and forth.</summary>
        private IEnumerator Clip(GameHost host, RoomAnimTest walker, int seconds, Func<bool> late) => Record(host, "clip", seconds, true, late);

        /// <summary>
        /// Lane R12 (<c>--foliage-orbit-clip=S</c>): full-resolution 60 fps clip with the third-person camera orbiting
        /// smoothly around the party leader so paving normal/parallax relief, joint plants, vines, and the still woods
        /// canopy can be verified in motion.
        /// </summary>
        private IEnumerator OrbitClip(GameHost host, int seconds, Func<bool> late)
        {
            var modes = CameraModes.Instance;
            float savedZoom = modes != null ? modes.Zoom : 1f;
            if (modes != null)
            {
                modes.Ask(CameraMode.Third);
                modes.Zoom = .72f;
                for (int i = 0; i < 24; i++) yield return null;
            }
            string dir = Path.Combine(_dir, "orbit-clip");
            _stopWriter = false;
            Directory.CreateDirectory(dir);
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var writer = new Thread(() =>
            {
                while (true)
                {
                    while (_pictures.TryDequeue(out var p))
                    {
                        var bytes = ImageConversion.EncodeArrayToJPG(p.Data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)p.W, (uint)p.H, 0, 90);
                        File.WriteAllBytes(p.Path, bytes);
                        Interlocked.Decrement(ref _pending);
                    }
                    if (_stopWriter) break;
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            writer.Start();

            RenderTexture? rt = null;
            int kept = 0;
            double start = Time.realtimeSinceStartupAsDouble;
            var dts = new List<double>();
            while (Time.realtimeSinceStartupAsDouble - start < seconds && !late())
            {
                if (modes != null) modes.OrbitYaw += 18f * Mathf.Min(Time.unscaledDeltaTime, .05f);
                yield return new WaitForEndOfFrame();
                dts.Add(Time.unscaledDeltaTime * 1000);
                int w = Screen.width, h = Screen.height;
                if (rt == null || rt.width != w || rt.height != h)
                {
                    if (rt != null) { rt.Release(); Destroy(rt); }
                    rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                }
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string path = Path.Combine(dir, $"{kept:0000}.jpg");
                int rw = rt.width, rh = rt.height;
                Interlocked.Increment(ref _pending);
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, r =>
                {
                    if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                    var data = r.GetData<byte>().ToArray();
                    if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, rw * 4, rh);
                    _pictures.Enqueue((path, data, rw, rh));
                });
                kept++;
            }
            double waitUntil = Time.realtimeSinceStartupAsDouble + 25;
            while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) yield return null;
            _stopWriter = true;
            writer.Join(5000);
            if (rt != null) { rt.Release(); Destroy(rt); }
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            if (modes != null) { modes.Zoom = savedZoom; modes.Ask(CameraMode.Game); }
            dts.Sort();
            double median = dts.Count > 0 ? dts[dts.Count / 2] : 0, p95 = Percentile(dts, .95);
            _report.AppendLine(FormattableString.Invariant($"  orbit-clip: {kept} frames in {seconds} s ({Screen.width}x{Screen.height}), frame time median {median:F1} ms, p95 {p95:F1} ms (16.7 ms is 60 fps): {dir}"));
        }

        /// <summary>
        /// Every frame at a 60 fps cap for <paramref name="seconds"/> into <c>DIR/<paramref name="name"/></c>: while
        /// the leader walks (<paramref name="walk"/>), or with the game running and the camera held on a view.
        /// </summary>
        private IEnumerator Record(GameHost host, string name, int seconds, bool walk, Func<bool> late)
        {
            string dir = Path.Combine(_dir, name);
            _stopWriter = false;
            Directory.CreateDirectory(dir);
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var writer = new Thread(() =>
            {
                while (true)
                {
                    while (_pictures.TryDequeue(out var p))
                    {
                        var bytes = ImageConversion.EncodeArrayToJPG(p.Data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)p.W, (uint)p.H, 0, 90);
                        File.WriteAllBytes(p.Path, bytes);
                        Interlocked.Decrement(ref _pending);
                    }
                    if (_stopWriter) break;
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            writer.Start();
            // walk: hold the leader's forward key, turning a quarter each two seconds (the third-person camera looks on)
            var game = host.Game;
            int up = ScanCode.Of(UnityEngine.InputSystem.Key.UpArrow)!.Value, left = ScanCode.Of(UnityEngine.InputSystem.Key.LeftArrow)!.Value;
            if (walk) host.Capture(this, true);
            RenderTexture? rt = null, small = null;
            int frames = 0, kept = 0;
            double start = Time.realtimeSinceStartupAsDouble, lastMove = start;
            Vector3? lastAt = null;
            var dts = new List<double>();
            while (Time.realtimeSinceStartupAsDouble - start < seconds && !late())
            {
                double t = Time.realtimeSinceStartupAsDouble - start;
                bool turning = (int)(t / 2) % 2 == 1;
                if (walk) { game?.ScanInput(up, true); game?.ScanInput(left, turning); }
                yield return new WaitForEndOfFrame();
                dts.Add(Time.unscaledDeltaTime * 1000);
                int w = Screen.width, h = Screen.height;
                if (rt == null || rt.width != w || rt.height != h)
                {
                    if (rt != null) { rt.Release(); Destroy(rt); }
                    if (small != null) { small.Release(); Destroy(small); }
                    rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                    small = new RenderTexture(Mathf.Max(w / 2, 1), Mathf.Max(h / 2, 1), 0, RenderTextureFormat.ARGB32);
                }
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                Graphics.Blit(rt, small);
                string path = Path.Combine(dir, $"{kept:0000}.jpg");
                int sw = small!.width, sh = small.height;
                Interlocked.Increment(ref _pending);
                AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                {
                    if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                    // the screen grab comes back upside down where UVs start at the top (Vulkan on the test box)
                    var data = r.GetData<byte>().ToArray();
                    if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, sw * 4, sh);
                    _pictures.Enqueue((path, data, sw, sh));
                });
                kept++; frames++;
                // stuck: no movement for 5 s
                if (walk && Player(host) is { } at)
                {
                    if (lastAt == null || (at - lastAt.Value).sqrMagnitude > .25f) { lastAt = at; lastMove = Time.realtimeSinceStartupAsDouble; }
                    else if (Time.realtimeSinceStartupAsDouble - lastMove > 5) { _report.AppendLine($"  clip: the leader stood still for 5 s at {at} (walked into something); clip cut at {kept} frames"); break; }
                }
            }
            if (walk)
            {
                game?.ScanInput(up, false);
                game?.ScanInput(left, false);
                host.Capture(this, false);
            }
            double waitUntil = Time.realtimeSinceStartupAsDouble + 20;
            while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) yield return null;
            _stopWriter = true;
            writer.Join(5000);
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (small != null) { small.Release(); Destroy(small); }
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            dts.Sort();
            double median = dts.Count > 0 ? dts[dts.Count / 2] : 0, p95 = dts.Count > 0 ? dts[(int)(dts.Count * .95)] : 0;
            _report.AppendLine(FormattableString.Invariant($"  {name}: {kept} frames in {seconds} s, frame time median {median:F1} ms, p95 {p95:F1} ms (16.7 ms is 60 fps): {dir}"));
        }

        private volatile bool _stopWriter;

        private static Vector3? Player(GameHost host)
        {
            foreach (var actor in host.View.Actors())
                if (actor.Actor.Player) return actor.Root.Origin;
            return null;
        }

        /// <summary>
        /// Lane B83 (<c>--foliage-room-clip=S</c>): walks out of Besaid beach (<c>bsil00</c>) into the next room
        /// (<c>bsil02</c>) using the same Down+Left walk as <c>--bench=besaid-walk</c>, capturing every rendered frame
        /// at a 60 fps cap and logging the exact frame and wall time when the room changes, plants arrive, and grass arrives.
        /// </summary>
        private IEnumerator RoomChangeClip(GameHost host, FoliageRuntime foliage, int seconds, Func<bool> late, Action<bool> verdict)
        {
            while (!late() && !Settled(host)) yield return null;
            if (late()) { _report.AppendLine("FAIL: timed out before initial room settled"); verdict(false); yield break; }
            double settle = Time.realtimeSinceStartupAsDouble + 2.0;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;

            string startRoom = StateView3D.Instance!.MapLevel;
            string dir = Path.Combine(_dir, "room-change");
            Directory.CreateDirectory(dir);
            _stopWriter = false;
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;

            var writer = new Thread(() =>
            {
                while (true)
                {
                    while (_pictures.TryDequeue(out var p))
                    {
                        var bytes = ImageConversion.EncodeArrayToJPG(p.Data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)p.W, (uint)p.H, 0, 90);
                        File.WriteAllBytes(p.Path, bytes);
                        Interlocked.Decrement(ref _pending);
                    }
                    if (_stopWriter) break;
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            writer.Start();

            var game = host.Game;
            int down = ScanCode.Of(UnityEngine.InputSystem.Key.DownArrow)!.Value;
            int left = ScanCode.Of(UnityEngine.InputSystem.Key.LeftArrow)!.Value;
            host.Capture(this, true);
            bool holding = true;
            game?.ScanInput(down, true);
            game?.ScanInput(left, true);

            RenderTexture? rt = null;
            int kept = 0;
            bool changed = false;
            string newRoom = "";
            int changeFrame = -1, plantsFrame = -1, grassFrame = -1;
            double start = Time.realtimeSinceStartupAsDouble, lastMove = start;
            double changeTime = 0, plantsTime = 0, grassTime = 0;
            double maxChangeDtMs = 0;
            Vector3? lastAt = null;
            bool ok = true;

            while (Time.realtimeSinceStartupAsDouble - start < seconds && !late())
            {
                yield return new WaitForEndOfFrame();
                double now = Time.realtimeSinceStartupAsDouble;
                double dtMs = Time.unscaledDeltaTime * 1000.0;
                string curRoom = StateView3D.Instance?.MapLevel ?? "";

                if (!changed && curRoom.Length > 0 && curRoom != startRoom && curRoom.StartsWith("/map/", StringComparison.Ordinal))
                {
                    changed = true;
                    newRoom = curRoom;
                    changeFrame = kept;
                    changeTime = now;
                }

                if (changed)
                {
                    if (now - changeTime <= 1.5 && dtMs > maxChangeDtMs) maxChangeDtMs = dtMs;
                    if (holding && now - changeTime >= 0.35)
                    {
                        holding = false;
                        game?.ScanInput(down, false);
                        game?.ScanInput(left, false);
                    }
                    if (plantsFrame < 0 && foliage.Plants > 0) { plantsFrame = kept; plantsTime = now; }
                    if (grassFrame < 0 && (foliage.Blades > 0 || foliage.CoverCount > 0)) { grassFrame = kept; grassTime = now; }
                }

                int w = Screen.width, h = Screen.height;
                if (rt == null || rt.width != w || rt.height != h)
                {
                    if (rt != null) { rt.Release(); Destroy(rt); }
                    rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                }
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string path = Path.Combine(dir, $"{kept:0000}.jpg");
                int rw = rt.width, rh = rt.height;
                Interlocked.Increment(ref _pending);
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, r =>
                {
                    if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                    var data = r.GetData<byte>().ToArray();
                    if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, rw * 4, rh);
                    _pictures.Enqueue((path, data, rw, rh));
                });
                kept++;

                if (changed && now - changeTime >= 2.5) break;

                if (!changed && Player(host) is { } at)
                {
                    if (lastAt == null || (at - lastAt.Value).sqrMagnitude > .25f) { lastAt = at; lastMove = now; }
                    else if (now - lastMove > 5.0)
                    {
                        _report.AppendLine($"FAIL: room-change clip leader stood still for 5 s at {at}");
                        ok = false;
                        break;
                    }
                }
            }

            if (holding)
            {
                game?.ScanInput(down, false);
                game?.ScanInput(left, false);
            }
            host.Capture(this, false);
            double waitUntil = Time.realtimeSinceStartupAsDouble + 20;
            while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) yield return null;
            _stopWriter = true;
            writer.Join(5000);
            if (rt != null) { rt.Release(); Destroy(rt); }
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;

            if (!changed)
            {
                _report.AppendLine($"FAIL: room never changed from {startRoom} in {seconds} s");
                ok = false;
            }
            else
            {
                double plantsMs = plantsFrame >= 0 ? (plantsTime - changeTime) * 1000.0 : -1;
                double grassMs = grassFrame >= 0 ? (grassTime - changeTime) * 1000.0 : -1;
                _report.AppendLine(FormattableString.Invariant(
                    $"room-change {startRoom} -> {newRoom}: {kept} frames at 60 fps cap in {dir}; changeFrame={changeFrame}, plantsFrame={plantsFrame} (+{(plantsFrame >= 0 ? plantsFrame - changeFrame : -1)}f, {plantsMs:F1} ms), grassFrame={grassFrame} (+{(grassFrame >= 0 ? grassFrame - changeFrame : -1)}f, {grassMs:F1} ms), maxChangeDt={maxChangeDtMs:F1} ms, plants={foliage.Plants}, blades={foliage.Blades}, cover={foliage.CoverCount}, setupMs={foliage.SetupMs:F1}, popin={foliage.UncoveredFramesBeforeReveal}f uncovered, hold={foliage.LastRevealHoldMs:F0} ms"));
                if (GameSettings.Flag("foliage-popin-check") && foliage.UncoveredFramesBeforeReveal > 0)
                { ok = false; _report.AppendLine($"FAIL: {newRoom} showed {foliage.UncoveredFramesBeforeReveal} frame(s) before its foliage was revealed"); }
            }
            verdict(ok);
        }

        private IEnumerator AuditView(FoliageRuntime foliage, string shot, Texture2D offTex)
        {
            bool wasGrass = foliage.GrassOn;
            var features = new (string Tag, bool Plants, bool Grass, float Wind, float Current, float Trans, float Var)[]
            {
                ("wind", true, false, 1, 0, 0, 0),
                ("current", true, false, 0, 1, 0, 0),
                ("translucency", true, false, 0, 0, 1, 0),
                ("variation", true, false, 0, 0, 0, 1),
                ("grass", false, true, 1, 0, 0, 0),
            };
            var offPx = offTex.GetPixels32();
            int w = offTex.width, h = offTex.height;
            foreach (var f in features)
            {
                foliage.Apply(f.Plants);
                foliage._grassSolo = !f.Plants && f.Grass;
                foliage.GrassOn = f.Grass;
                foliage.WindScale = f.Wind;
                foliage.CurrentScale = f.Current;
                foliage.TranslucencyScale = f.Trans;
                foliage.VariationScale = f.Var;
                yield return null;
                yield return null;
                Texture2D? pic = null;
                yield return Shot(Path.Combine(_dir, $"{shot}-only-{f.Tag}.png"), t => pic = t);
                if (pic != null)
                {
                    var px = pic.GetPixels32();
                    var diffPx = new Color32[px.Length];
                    long d12 = 0, d2 = 0, sum = 0;
                    int maxD = 0;
                    for (int i = 0; i < px.Length && i < offPx.Length; i++)
                    {
                        int dr = Math.Abs(px[i].r - offPx[i].r);
                        int dg = Math.Abs(px[i].g - offPx[i].g);
                        int db = Math.Abs(px[i].b - offPx[i].b);
                        int s = dr + dg + db;
                        sum += s;
                        if (s > 12) d12++;
                        if (s > 2) d2++;
                        int m = Math.Max(dr, Math.Max(dg, db));
                        if (m > maxD) maxD = m;
                        diffPx[i] = new Color32((byte)Math.Min(255, dr * 8), (byte)Math.Min(255, dg * 8), (byte)Math.Min(255, db * 8), 255);
                    }
                    var diffTex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    diffTex.SetPixels32(diffPx);
                    diffTex.Apply();
                    try { File.WriteAllBytes(Path.Combine(_dir, $"{shot}-diff8-{f.Tag}.png"), diffTex.EncodeToPNG()); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogError($"ffx foliage audit: {e.Message}"); }
                    Destroy(diffTex);
                    Destroy(pic);
                    double mean = sum / (3.0 * Math.Max(1, px.Length));
                    _report.AppendLine(FormattableString.Invariant(
                        $"    audit {shot} [{f.Tag}-only vs off]: px>12={d12}, px>2={d2}, mean={mean:F3}, max={maxD}"));
                }
            }
            foliage._grassSolo = false;
            foliage.WindScale = foliage.CurrentScale = foliage.TranslucencyScale = foliage.VariationScale = 1;
            foliage.GrassOn = wasGrass;
            foliage.Apply(true);
            yield return null;
        }

        // ---- the cost --------------------------------------------------------------------------------------------------

        private static ProfilerRecorder StartRecorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Percentile(List<double> sorted, double p) =>
            sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * p))];

        private static double Mean(List<double> values)
        {
            if (values.Count == 0) return 0;
            double s = 0;
            for (int i = 0; i < values.Count; i++) s += values[i];
            return s / values.Count;
        }

        private IEnumerator Cost(GameHost host, FoliageRuntime foliage, int seconds)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            ProfilerRecorder gpu = StartRecorder(ProfilerCategory.Render, "GPU Frame Time"),
                main = StartRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time"),
                render = StartRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time"),
                wait = StartRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time"),
                gfxWait = StartRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread"),
                // lane B558: draw and SetPass calls per frame (a release player keeps both), so a batching change shows
                draws = StartRecorder(ProfilerCategory.Render, "Draw Calls Count"),
                setPass = StartRecorder(ProfilerCategory.Render, "SetPass Calls Count");
            bool wCov = foliage.CoverOn, wMos = foliage.MossOn, wBus = foliage.BushesOn, wUnd = foliage.UnderwaterOn, wDet = foliage.DetailOn;
            bool wGrass = foliage.GrassOn;
            bool r12 = GameSettings.Flag("foliage-r12");
            var phases = r12
                ? new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[]
                {
                    ("classic",     false, false, false, false, false, false, false, false, false),
                    ("before-r12",  true,  false, false, true,  true,  true,  true,  true,  true),
                    ("+path-detail",true,  true,  false, true,  true,  true,  true,  true,  true),
                    ("+vines",      true,  true,  true,  true,  true,  true,  true,  true,  true),
                }
                : new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[]
                {
                    ("off",         false, false, false, false, false, false, false, false, false),
                    ("r6",          true,  false, false, true,  false, false, false, false, false),
                    ("+cover",      true,  false, false, true,  true,  false, false, false, false),
                    ("+moss",       true,  false, false, true,  true,  true,  false, false, false),
                    ("+bushes",     true,  false, false, true,  true,  true,  true,  false, false),
                    ("+underwater", true,  false, false, true,  true,  true,  true,  true,  false),
                    ("+detail",     true,  false, false, true,  true,  true,  true,  true,  true),
                };
            // Lane B404: a room with a region set (Macalania's crystal pieces) measures it as one more phase, the set
            // off in every phase before it.
            bool wCrystal = foliage.CrystalOn;
            bool crystalPhase = !r12 && wCrystal && foliage.CrystalCount > 0;
            int crystalAt = int.MaxValue;
            if (crystalPhase)
            {
                var withCrystal = new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[phases.Length + 1];
                Array.Copy(phases, withCrystal, phases.Length);
                withCrystal[phases.Length] = ("+crystal", true, false, false, true, true, true, true, true, true);
                phases = withCrystal;
                crystalAt = phases.Length - 1;
            }
            // Lane B548: a frozen-lake room (Macalania's lake look on its own ice and snow) measures the lake as one
            // more phase, the lake off in every phase before it.
            bool wLake = foliage.LakeOn;
            bool lakePhase = !r12 && wLake && foliage.LakeMaterials > 0;
            int lakeAt = int.MaxValue;
            if (lakePhase)
            {
                var withLake = new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[phases.Length + 1];
                Array.Copy(phases, withLake, phases.Length);
                withLake[phases.Length] = ("+lake", true, false, false, true, true, true, true, true, true);
                phases = withLake;
                lakeAt = phases.Length - 1;
            }
            // Lane B550: a room with hero pieces measures them as the last phase, the pieces off in every phase before
            // it, so +heroes minus the phase before is their own cost.
            bool wHeroes = foliage.HeroesOn;
            bool heroesPhase = !r12 && wHeroes && foliage.HeroCount > 0;
            int heroesAt = int.MaxValue;
            if (heroesPhase)
            {
                var withHeroes = new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[phases.Length + 1];
                Array.Copy(phases, withHeroes, phases.Length);
                withHeroes[phases.Length] = ("+heroes", true, false, false, true, true, true, true, true, true);
                phases = withHeroes;
                heroesAt = phases.Length - 1;
            }
            // Lane B578: the Moonflow's copies of its own plants, the same way: off in every phase before +moonflow.
            bool wMoonflow = foliage.MoonflowOn;
            bool moonflowPhase = !r12 && wMoonflow && foliage.MoonflowCopies > 0;
            int moonflowAt = int.MaxValue;
            if (moonflowPhase)
            {
                var withMoonflow = new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[phases.Length + 1];
                Array.Copy(phases, withMoonflow, phases.Length);
                withMoonflow[phases.Length] = ("+moonflow", true, false, false, true, true, true, true, true, true);
                phases = withMoonflow;
                moonflowAt = phases.Length - 1;
            }
            // Lane B549: a forest room (FloraForest's plants, light, wood and air) measures the forest as one more phase,
            // the forest off in every phase before it.
            bool wForest = foliage.ForestOn;
            bool forestPhase = !r12 && wForest && (foliage.ForestPlants > 0 || foliage.ForestLights > 0 || foliage.ForestWoodMats > 0);
            int forestAt = int.MaxValue;
            if (forestPhase)
            {
                var withForest = new (string Name, bool On, bool PathOn, bool VinesOn, bool Grass, bool Cov, bool Mos, bool Bus, bool Und, bool Det)[phases.Length + 1];
                Array.Copy(phases, withForest, phases.Length);
                withForest[phases.Length] = ("+forest", true, false, false, true, true, true, true, true, true);
                phases = withForest;
                forestAt = phases.Length - 1;
            }
            var gpuS = new List<double>[phases.Length];
            var mainWorkS = new List<double>[phases.Length];
            var renderS = new List<double>[phases.Length];
            var gapS = new List<double>[phases.Length];
            var drawSum = new double[phases.Length];
            var setPassSum = new double[phases.Length];
            var countN = new int[phases.Length];
            for (int k = 0; k < phases.Length; k++)
            {
                gpuS[k] = new List<double>(); mainWorkS[k] = new List<double>();
                renderS[k] = new List<double>(); gapS[k] = new List<double>();
            }
            for (int round = 0; round < 2; round++)
            {
                for (int k = 0; k < phases.Length; k++)
                {
                    var ph = phases[k];
                    foliage.GrassOn = ph.Grass;
                    foliage.SetFloraLayers(ph.Cov, ph.Mos, ph.Bus, ph.Und, ph.Det);
                    // each added layer stays on in every phase after its own
                    if (crystalPhase) foliage.CrystalOn = k >= crystalAt;
                    if (lakePhase) foliage.LakeOn = k >= lakeAt;
                    if (heroesPhase) foliage.HeroesOn = k >= heroesAt;
                    if (moonflowPhase) foliage.MoonflowOn = k >= moonflowAt;
                    if (forestPhase) foliage.ForestOn = k >= forestAt;
                    foliage.Apply(ph.On, ph.PathOn, ph.VinesOn);
                    double until = Time.realtimeSinceStartupAsDouble + seconds;
                    int n = -30;
                    while (Time.realtimeSinceStartupAsDouble < until)
                    {
                        yield return null;
                        if (++n <= 0) continue;
                        double g = gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0 ? gpu.LastValue * 1e-6 : 0;
                        double m = main.Valid && main.Count > 0 ? main.LastValue * 1e-6 : 0;
                        double w = wait.Valid && wait.Count > 0 ? wait.LastValue * 1e-6 : 0;
                        double gw = gfxWait.Valid && gfxWait.Count > 0 ? gfxWait.LastValue * 1e-6 : 0;
                        double r = render.Valid && render.Count > 0 ? render.LastValue * 1e-6 : 0;
                        if (g > 0) gpuS[k].Add(g);
                        if (m > 0) mainWorkS[k].Add(Math.Max(0, m - Math.Max(w, gw)));
                        if (r > 0) renderS[k].Add(r);
                        gapS[k].Add(Time.unscaledDeltaTime * 1000);
                        if (draws.Valid && setPass.Valid && draws.Count > 0)
                        {
                            drawSum[k] += draws.LastValue; setPassSum[k] += setPass.LastValue; countN[k]++;
                        }
                    }
                }
            }
            foliage.GrassOn = wGrass;
            foliage.SetFloraLayers(wCov, wMos, wBus, wUnd, wDet);
            foliage.CrystalOn = wCrystal;
            foliage.LakeOn = wLake;
            foliage.HeroesOn = wHeroes;
            foliage.MoonflowOn = wMoonflow;
            foliage.ForestOn = wForest;
            foliage.Apply(true, true, true);
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();
            if (wait.Valid) wait.Dispose();
            if (gfxWait.Valid) gfxWait.Dispose();
            if (draws.Valid) draws.Dispose();
            if (setPass.Valid) setPass.Dispose();
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  cost ({0} s x2 rounds/phase, uncapped, {1}x{2}; plants={3}, blades={4}, cover={5}, moss={6}m, bushes={7}, underwater={8}, detail={9}, path={10}m, joints={11}, vines={12}, heroes={13}, moonflow={14}):",
                seconds, Screen.width, Screen.height, foliage.Plants, foliage.Blades, foliage.CoverCount, foliage.MossMaterials, foliage.BushCount, foliage.UnderwaterCount, foliage.DetailCount,
                foliage.PathMaterials, foliage.JointPlantCount, foliage.VineCount, foliage.HeroCount, foliage.MoonflowCopies));
            for (int k = 0; k < phases.Length; k++)
            {
                gpuS[k].Sort(); mainWorkS[k].Sort(); renderS[k].Sort(); gapS[k].Sort();
                double dGpu = k > 0 ? Mean(gpuS[k]) - Mean(gpuS[k - 1]) : 0;
                double dMain = k > 0 ? Mean(mainWorkS[k]) - Mean(mainWorkS[k - 1]) : 0;
                _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    cost {0,-12}: main-work {1:F3} ms (p95 {2:F3}, p99 {3:F3}, d{4:+0.000;-0.000;0.000}), render {5:F3} ms (p95 {6:F3}, p99 {7:F3}), GPU {8:F3} ms (p95 {9:F3}, p99 {10:F3}, d{11:+0.000;-0.000;0.000}), gap {12:F2} ms (p95 {13:F2}), n={14}, draws {15:F0}, setpass {16:F0}",
                    phases[k].Name,
                    Mean(mainWorkS[k]), Percentile(mainWorkS[k], .95), Percentile(mainWorkS[k], .99), dMain,
                    Mean(renderS[k]), Percentile(renderS[k], .95), Percentile(renderS[k], .99),
                    Mean(gpuS[k]), Percentile(gpuS[k], .95), Percentile(gpuS[k], .99), dGpu,
                    Mean(gapS[k]), Percentile(gapS[k], .95), gapS[k].Count,
                    countN[k] > 0 ? drawSum[k] / countN[k] : 0, countN[k] > 0 ? setPassSum[k] / countN[k] : 0));
            }
            if (r12 && phases.Length >= 4)
            {
                double totalMain = Mean(mainWorkS[3]) - Mean(mainWorkS[1]);
                double totalRender = Mean(renderS[3]) - Mean(renderS[1]);
                double totalGpu = Mean(gpuS[3]) - Mean(gpuS[1]);
                _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    cost R12 total (+vines+path vs before-r12): main-work {0:+0.000;-0.000;0.000} ms, render {1:+0.000;-0.000;0.000} ms, GPU {2:+0.000;-0.000;0.000} ms",
                    totalMain, totalRender, totalGpu));
            }
        }

        /// <summary>
        /// Lane B141: the fade distances before (1x, the pre-B141 table) and after (<see cref="FoliageDistances.Scale"/>)
        /// in the same room: a held picture of each from the game's camera (and each <c>--foliage-cam</c> view), then
        /// <paramref name="seconds"/> s of each with the game running, two rounds, uncapped: main-thread work (minus the
        /// present waits), render thread and GPU, mean and p95/p99.
        /// </summary>
        private IEnumerator DistanceAB(GameHost host, FoliageRuntime foliage, string name, int seconds)
        {
            float after = foliage.DistanceScale, before = 1f;
            var scales = new[] { before, after };
            string[] tags = { "dist-1x", FormattableString.Invariant($"dist-{after:0.#}x") };
            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            for (int i = 0; i < 4; i++) yield return null;
            var pics = new Texture2D?[2];
            for (int k = 0; k < 2; k++)
            {
                foliage.DistanceScale = scales[k];
                for (int i = 0; i < 3; i++) yield return null;
                int slot = k;
                yield return Shot(Path.Combine(_dir, $"{name}-{tags[k]}.png"), t => pics[slot] = t);
            }
            _report.AppendLine($"  {name}: {DiffPixels(pics[0], pics[1])} pixel(s) differ between the 1x and {after:0.#}x fade distances");
            foreach (var t in pics) if (t != null) Destroy(t);
            // a long view down the room's planted ground (the game's cameras are close): from one end of the plants'
            // longest extent, raised, across to the other end, so the far plants are where the fade distances show
            if (FarView(foliage) is { } far)
            {
                var holder = gameObject.GetComponent<FoliageViewCamera>() ?? gameObject.AddComponent<FoliageViewCamera>();
                holder.Hold = far;
                var farPics = new Texture2D?[2];
                for (int k = 0; k < 2; k++)
                {
                    foliage.DistanceScale = scales[k];
                    for (int i = 0; i < 4; i++) yield return null;
                    int slot = k;
                    yield return Shot(Path.Combine(_dir, $"{name}-far-{tags[k]}.png"), t => farPics[slot] = t);
                }
                holder.Hold = null;
                _report.AppendLine(FormattableString.Invariant(
                    $"  {name}: far view {far.Eye} -> {far.Target} ({Vector3.Distance(far.Eye, far.Target):F0} units): {DiffPixels(farPics[0], farPics[1])} pixel(s) differ between 1x and {after:0.#}x"));
                foreach (var t in farPics) if (t != null) Destroy(t);
            }
            GameStateView.Frozen = false;
            host.HoldPause(this, false);
            if (GameSettings.Arg("foliage-cam") is { Length: > 0 } spec)
                for (int k = 0; k < 2; k++)
                {
                    foliage.DistanceScale = scales[k];
                    yield return CustomViews(host, foliage, $"{name}-{tags[k]}", spec);
                }

            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            ProfilerRecorder gpu = StartRecorder(ProfilerCategory.Render, "GPU Frame Time"),
                main = StartRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time"),
                render = StartRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time"),
                wait = StartRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time"),
                gfxWait = StartRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var gpuS = new[] { new List<double>(), new List<double>() };
            var mainS = new[] { new List<double>(), new List<double>() };
            var renderS = new[] { new List<double>(), new List<double>() };
            for (int round = 0; round < 2; round++)
                for (int k = 0; k < 2; k++)
                {
                    foliage.DistanceScale = scales[k];
                    double until = Time.realtimeSinceStartupAsDouble + seconds;
                    int n = -30;
                    while (Time.realtimeSinceStartupAsDouble < until)
                    {
                        yield return null;
                        if (++n <= 0) continue;
                        double g = gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0 ? gpu.LastValue * 1e-6 : 0;
                        double m = main.Valid && main.Count > 0 ? main.LastValue * 1e-6 : 0;
                        double w = wait.Valid && wait.Count > 0 ? wait.LastValue * 1e-6 : 0;
                        double gw = gfxWait.Valid && gfxWait.Count > 0 ? gfxWait.LastValue * 1e-6 : 0;
                        double r = render.Valid && render.Count > 0 ? render.LastValue * 1e-6 : 0;
                        if (g > 0) gpuS[k].Add(g);
                        if (m > 0) mainS[k].Add(Math.Max(0, m - Math.Max(w, gw)));
                        if (r > 0) renderS[k].Add(r);
                    }
                }
            foliage.DistanceScale = after;
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();
            if (wait.Valid) wait.Dispose();
            if (gfxWait.Valid) gfxWait.Dispose();
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  {0}: distance cost ({1} s x2 rounds each, uncapped, {2}x{3}; blades={4}, cover={5}, bushes={6}, underwater={7}, detail={8}):",
                name, seconds, Screen.width, Screen.height, foliage.Blades, foliage.CoverCount, foliage.BushCount, foliage.UnderwaterCount, foliage.DetailCount));
            for (int k = 0; k < 2; k++)
            {
                gpuS[k].Sort(); mainS[k].Sort(); renderS[k].Sort();
                _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "    distance {0,-8}: main-work {1:F3} ms (p95 {2:F3}, p99 {3:F3}), render {4:F3} ms (p95 {5:F3}, p99 {6:F3}), GPU {7:F3} ms (p95 {8:F3}, p99 {9:F3}), n={10}",
                    tags[k], Mean(mainS[k]), Percentile(mainS[k], .95), Percentile(mainS[k], .99),
                    Mean(renderS[k]), Percentile(renderS[k], .95), Percentile(renderS[k], .99),
                    Mean(gpuS[k]), Percentile(gpuS[k], .95), Percentile(gpuS[k], .99), gpuS[k].Count));
            }
            _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "    distance delta: main-work {0:+0.000;-0.000;0.000} ms, render {1:+0.000;-0.000;0.000} ms, GPU {2:+0.000;-0.000;0.000} ms (p99 {3:+0.000;-0.000;0.000})",
                Mean(mainS[1]) - Mean(mainS[0]), Mean(renderS[1]) - Mean(renderS[0]), Mean(gpuS[1]) - Mean(gpuS[0]),
                Percentile(gpuS[1], .99) - Percentile(gpuS[0], .99)));
        }

        /// <summary>
        /// Lane grass-cull: what the plants cost by where the camera looks. Three views: the game's own camera, one from
        /// the thickest of the planted ground to where most of it lies, and one from the same eye to where least of it
        /// does (<see cref="AlongAndAway"/>); each with ambient occlusion on and off (on, the plants draw a second time in
        /// the depth-normals prepass). First a held picture of each at one wind clock, then <paramref name="seconds"/> s of
        /// each with the game running, uncapped, in two rounds, with only the plants in view drawn ("seen") and with every
        /// plant ("all", as before lane grass-cull).
        /// </summary>
        private IEnumerator ViewCost(GameHost host, FoliageRuntime foliage, string name, int seconds)
        {
            var views = new List<(string Tag, FoliageView? View)> { ("game", null) };
            if (AlongAndAway(foliage) is { } pair)
            {
                views.Add(("along", pair.Along));
                views.Add(("away", pair.Away));
                _report.AppendLine(FormattableString.Invariant(
                    $"  {name}: views from {pair.Along.Eye:F1}, along to {pair.Along.Target:F1}, away to {pair.Away.Target:F1}"));
            }
            var holder = gameObject.GetComponent<FoliageViewCamera>() ?? gameObject.AddComponent<FoliageViewCamera>();
            var occlusion = new[] { true, false };
            foliage.Apply(true, true, true);

            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            foliage.HeldClock = 100;
            foreach (bool ao in occlusion)
            {
                AmbientOcclusion.AmbientOcclusionRuntime.SetOverride(ao);
                foreach (var (tag, view) in views)
                {
                    holder.Hold = view;
                    for (int i = 0; i < 6; i++) yield return null;
                    string shot = $"{name}-view-{tag}-ao-{(ao ? "on" : "off")}";
                    // the same held frame by turns with the plants the camera sees and with every plant: a few pixels of some
                    // rooms change by themselves from frame to frame, so each kind is taken three times
                    var seen = new Texture2D?[3];
                    var all = new Texture2D?[3];
                    for (int turn = 0; turn < 3; turn++)
                    {
                        int slot = turn;
                        PlantView.DrawAll = false;
                        yield return null;
                        yield return Shot(Path.Combine(_dir, shot + (turn == 0 ? ".png" : $"-{turn + 1}.png")), t => seen[slot] = t);
                        PlantView.DrawAll = true;
                        yield return null;
                        yield return Shot(Path.Combine(_dir, $"{shot}-all{(turn == 0 ? "" : $"-{turn + 1}")}.png"), t => all[slot] = t);
                    }
                    PlantView.DrawAll = false;
                    long between = long.MaxValue, among = long.MaxValue;
                    for (int i = 0; i < 3; i++)
                        for (int k = 0; k < 3; k++)
                        {
                            between = Math.Min(between, Unequal(seen[i], all[k]));
                            if (i < k) among = Math.Min(among, Math.Min(Unequal(seen[i], seen[k]), Unequal(all[i], all[k])));
                        }
                    _report.AppendLine($"  {shot}: {between} pixel(s) differ between the plants in view and every plant drawn (closest of 3 x 3; {among} between two pictures of one kind)");
                    foreach (var t in seen) if (t != null) Destroy(t);
                    foreach (var t in all) if (t != null) Destroy(t);
                }
            }
            foliage.HeldClock = null;
            GameStateView.Frozen = false;
            host.HoldPause(this, false);

            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var work = new Dictionary<string, FrameWork>();
            using (var recorders = new WorkRecorders())
                for (int round = 0; round < 2; round++)
                    foreach (bool ao in occlusion)
                    {
                        AmbientOcclusion.AmbientOcclusionRuntime.SetOverride(ao);
                        foreach (var (tag, view) in views)
                        {
                            holder.Hold = view;
                            foreach (bool every in new[] { false, true })
                            {
                                PlantView.DrawAll = every;
                                string key = $"{tag,-6} ao {(ao ? "on " : "off")} {(every ? "all " : "seen")}";
                                if (!work.TryGetValue(key, out var w)) work[key] = w = new FrameWork();
                                double until = Time.realtimeSinceStartupAsDouble + seconds;
                                for (int n = -30; Time.realtimeSinceStartupAsDouble < until; n++)
                                {
                                    yield return null;
                                    if (n >= 0) recorders.Take(w);
                                }
                            }
                            PlantView.DrawAll = false;
                        }
                    }
            AmbientOcclusion.AmbientOcclusionRuntime.SetOverride(null);
            holder.Hold = null;
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            _report.AppendLine(FormattableString.Invariant(
                $"  {name}: view cost ({seconds} s x2 rounds each, uncapped, {Screen.width}x{Screen.height}; blades={foliage.Blades}, cover={foliage.CoverCount}, bushes={foliage.BushCount}, underwater={foliage.UnderwaterCount}, detail={foliage.DetailCount}, joints={foliage.JointPlantCount}, crystal={foliage.CrystalCount}; colour copy {StateView3D.ColourCopy}):"));
            foreach (var kv in work) _report.AppendLine($"    view {kv.Key}: {kv.Value.Summary()}");
        }

        /// <summary>Samples of one phase: main-thread work less its present waits, render thread, GPU (ms) and draws.</summary>
        private sealed class FrameWork
        {
            public readonly List<double> Main = new(), Render = new(), Gpu = new(), Draws = new();

            public string Summary()
            {
                Main.Sort(); Render.Sort(); Gpu.Sort();
                return FormattableString.Invariant(
                    $"main-work {Mean(Main):F3} ms (p50 {Percentile(Main, .5):F3}, p95 {Percentile(Main, .95):F3}, p99 {Percentile(Main, .99):F3}), ")
                    + FormattableString.Invariant($"render {Mean(Render):F3} ms (p95 {Percentile(Render, .95):F3}, p99 {Percentile(Render, .99):F3}), ")
                    + FormattableString.Invariant($"GPU {Mean(Gpu):F3} ms (p50 {Percentile(Gpu, .5):F3}, p95 {Percentile(Gpu, .95):F3}, p99 {Percentile(Gpu, .99):F3}), ")
                    + FormattableString.Invariant($"draws {Mean(Draws):F0}, n={Gpu.Count}");
            }
        }

        /// <summary>
        /// Reads each frame's work. The main thread's is timed over the player loop, as <c>--bench</c> does: from the end
        /// of Unity's frame-limit and present wait to the end of the last phase, less the wait for the present in between
        /// (Unity's own main-thread counter takes a whole frame held by the display for waiting).
        /// </summary>
        private sealed class WorkRecorders : IDisposable
        {
            private readonly ProfilerRecorder _gpu = StartRecorder(ProfilerCategory.Render, "GPU Frame Time"),
                _render = StartRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time"),
                _gfxWait = StartRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread"),
                _draws = StartRecorder(ProfilerCategory.Render, "Draw Calls Count");
            private readonly PlayerLoopSystem _loop = PlayerLoop.GetCurrentPlayerLoop();
            private long _start = -1;
            private double _work;

            public WorkRecorders()
            {
                var timed = _loop;
                var phases = new List<PlayerLoopSystem>();
                foreach (var phase in _loop.subSystemList)
                {
                    var p = phase;
                    if (p.type == typeof(TimeUpdate))
                        p.subSystemList = With(p.subSystemList, typeof(TimeUpdate.WaitForLastPresentationAndUpdateTime), Begin);
                    phases.Add(p);
                }
                timed.subSystemList = With(phases.ToArray(), typeof(PostLateUpdate), End);
                PlayerLoop.SetPlayerLoop(timed);
            }

            private static PlayerLoopSystem[] With(PlayerLoopSystem[] systems, Type after, PlayerLoopSystem.UpdateFunction run)
            {
                var list = new List<PlayerLoopSystem>(systems);
                int at = list.FindIndex(x => x.type == after);
                if (at >= 0) list.Insert(at + 1, new PlayerLoopSystem { type = typeof(WorkRecorders), updateDelegate = run });
                return list.ToArray();
            }

            private void Begin() => _start = System.Diagnostics.Stopwatch.GetTimestamp();

            private void End()
            {
                if (_start < 0) return;
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - _start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                _work = Math.Max(0, ms - Ms(_gfxWait));
                _start = -1;
            }

            private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 ? r.LastValue * 1e-6 : 0;

            public void Take(FrameWork into)
            {
                double gpu = Ms(_gpu), render = Ms(_render);
                if (gpu > 0) into.Gpu.Add(gpu);
                if (_work > 0) into.Main.Add(_work);
                if (render > 0) into.Render.Add(render);
                if (_draws.Valid && _draws.Count > 0) into.Draws.Add(_draws.LastValue);
            }

            public void Dispose()
            {
                PlayerLoop.SetPlayerLoop(_loop);
                foreach (var r in new[] { _gpu, _render, _gfxWait, _draws }) if (r.Valid) r.Dispose();
            }
        }

        /// <summary>
        /// The two views of <see cref="ViewCost"/>, by rule in any planted room: the eye 1.5 m over the thickest patch of
        /// grass (the game's own plants where none is generated), looking to the side where most of it lies within
        /// 80 m, and to the side where least does.
        /// </summary>
        private static (FoliageView Along, FoliageView Away)? AlongAndAway(FoliageRuntime foliage)
        {
            var points = new List<Vector3>(foliage.GrassPoints);
            if (points.Count < 64) { points.Clear(); foliage.PlantPoints(points); }
            if (points.Count < 8 || !FoliageViews.Densest(points, 120, out var eye, out _)) return null;
            eye.y += 15;
            int most = -1, least = int.MaxValue;
            Vector3 along = default, away = default;
            for (int turn = 0; turn < 24; turn++)
            {
                var to = Quaternion.Euler(0, turn * 15, 0) * Vector3.forward;
                int seen = 0;
                foreach (var p in points)
                {
                    var d = new Vector3(p.x - eye.x, 0, p.z - eye.z);
                    if (d.sqrMagnitude < 800 * 800 && Vector3.Angle(d, to) < 40) seen++;
                }
                if (seen > most) { most = seen; along = to; }
                if (seen < least) { least = seen; away = to; }
            }
            FoliageView View(string tag, Vector3 to) =>
                new() { Name = tag, Eye = eye, Target = eye + to * 100 + Vector3.down * 12, Fov = 50 };
            return (View("along", along), View("away", away));
        }

        /// <summary>A view from one end of the room's plants (and grass) along their longest extent, eye raised.</summary>
        private static FoliageView? FarView(FoliageRuntime foliage)
        {
            var points = new List<Vector3>();
            foliage.PlantPoints(points, 8);
            points.AddRange(foliage.GrassPoints);
            if (points.Count < 8) return null;
            Vector3 min = points[0], max = points[0];
            foreach (var p in points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            var size = max - min;
            bool alongX = size.x >= size.z;
            float lift = Mathf.Max(20f, Mathf.Max(size.x, size.z) * .08f);
            var centre = (min + max) * .5f;
            var eye = alongX ? new Vector3(min.x, centre.y + lift, centre.z) : new Vector3(centre.x, centre.y + lift, min.z);
            var target = alongX ? new Vector3(max.x, centre.y, centre.z) : new Vector3(centre.x, centre.y, max.z);
            return new FoliageView { Name = "far", Eye = eye, Target = target, Fov = 50f };
        }

        private static void CountPathRenderTextures(out int total, out int pathRelief, out int pathTemp)
        {
            var all = Resources.FindObjectsOfTypeAll<RenderTexture>();
            total = all.Length;
            pathRelief = 0;
            pathTemp = 0;
            for (int i = 0; i < all.Length; i++)
            {
                var rt = all[i];
                if (rt == null) continue;
                string n = rt.name;
                if (n.EndsWith(" (path relief)", StringComparison.Ordinal)) pathRelief++;
                else if (n == "PathReliefTemp") pathTemp++;
            }
        }

        /// <summary>
        /// Lane B113 review check (<c>--foliage-path-leak=N</c>): verifies F7 look-switch round-trip, steady-state
        /// per-frame managed allocation with path detail on vs off, and zero RT/memory leak across N room changes
        /// plus clean zero-RT unload when PathDetail is disabled.
        /// </summary>
        private IEnumerator PathLeakCheck(GameHost host, FoliageRuntime foliage, int jumps, Func<bool> late, Action<bool> verdict)
        {
            bool ok = true;
            while (!late() && !Settled(host)) yield return null;
            while (!late() && !foliage.Ready) yield return null;
            if (late()) { _report.AppendLine("  FAIL: timed out before initial settle"); verdict(false); yield break; }
            for (int i = 0; i < 6; i++) yield return null;

            int startMap = host.View.Current!.World.Map;
            string startLevel = StateView3D.Instance!.MapLevel;
            _report.AppendLine(
                FormattableString.Invariant($"path-leak start: map {startMap} {startLevel}, path={foliage.PathMaterials}m, baked={foliage.PathUniqueBaked}, ")
                + FormattableString.Invariant($"scale={foliage.PathMeanReliefScale:F2}/{foliage.PathMaxReliefScale:F2}, indoor={foliage.RoomIndoorFactor:F2} [sky={foliage.RoomHasSky}, ceil={foliage.RoomCeilingCoverage:F2}], bake={foliage.PathBakeMs:F1}ms"));

            // 1. F7 Remastered -> Classic -> Remastered round-trip on a held frame
            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            for (int i = 0; i < 4; i++) yield return null;
            CountPathRenderTextures(out int f7Tot0, out int f7Path0, out int f7Tmp0);
            Texture2D? rem0 = null, cls0 = null, rem1 = null;
            yield return Shot(Path.Combine(_dir, "f7-rem-before.png"), t => rem0 = t);
            bool wasClassic = LiveLook.Classic;
            if (!LiveLook.Pinned)
            {
                LiveLook.Set(true, "path-leak-check");
                for (int i = 0; i < 4; i++) yield return null;
                bool effInClassic = FoliageRuntime.PathDetailEffective(UserSettings.Current);
                yield return Shot(Path.Combine(_dir, "f7-classic.png"), t => cls0 = t);
                LiveLook.Set(false, "path-leak-check");
                for (int i = 0; i < 4; i++) yield return null;
                bool effInRem = FoliageRuntime.PathDetailEffective(UserSettings.Current);
                yield return Shot(Path.Combine(_dir, "f7-rem-after.png"), t => rem1 = t);
                CountPathRenderTextures(out int f7Tot1, out int f7Path1, out int f7Tmp1);
                long roundTripDiff = DiffPixels(rem0, rem1);
                long classicDiff = DiffPixels(rem0, cls0);
                _report.AppendLine(FormattableString.Invariant(
                    $"  f7 round-trip: effClassic={effInClassic} effRem={effInRem} remVsClassic={classicDiff}px remBeforeVsAfter={roundTripDiff}px RTs {f7Tot0}->{f7Tot1} (path {f7Path0}->{f7Path1}, temp {f7Tmp0}->{f7Tmp1})"));
                if (effInClassic || !effInRem || f7Path1 != f7Path0 || roundTripDiff > 200)
                {
                    ok = false;
                    _report.AppendLine("  FAIL: F7 round-trip state, RT count, or visual mismatch");
                }
                if (LiveLook.Classic != wasClassic) LiveLook.Set(wasClassic, "path-leak-check");
            }
            if (rem0 != null) Destroy(rem0);
            if (cls0 != null) Destroy(cls0);
            if (rem1 != null) Destroy(rem1);
            GameStateView.Frozen = false;
            host.HoldPause(this, false);
            for (int i = 0; i < 4; i++) yield return null;

            // 2. Steady-state per-frame managed allocation (60 frames PathDetail OFF vs ON)
            const int allocFrames = 60;
            foliage.Apply(true, false, false);
            for (int i = 0; i < 10; i++) yield return null;
            long allocOff0 = AllocCounter.TotalBytes();
            for (int i = 0; i < allocFrames; i++) yield return null;
            long offTotal = AllocCounter.Since(allocOff0);
            long allocOff = offTotal >= 0 ? offTotal / allocFrames : -1;

            foliage.Apply(true, true, false);
            for (int i = 0; i < 10; i++) yield return null;
            long allocOn0 = AllocCounter.TotalBytes();
            for (int i = 0; i < allocFrames; i++) yield return null;
            long onTotal = AllocCounter.Since(allocOn0);
            long allocOn = onTotal >= 0 ? onTotal / allocFrames : -1;
            _report.AppendLine(offTotal < 0 || onTotal < 0
                ? FormattableString.Invariant($"  steady alloc ({allocFrames}f): {AllocCounter.NotMeasurable}")
                : FormattableString.Invariant(
                    $"  steady alloc ({allocFrames}f): path-off={allocOff} B/f, path-on={allocOn} B/f, delta={allocOn - allocOff:+#;-#;0} B/f"));

            // 3. N room jumps cycling klyt10 (108), bsyt00 (42), luca01 (104), startMap
            int[] cycle = { 108, 42, 104, startMap };
            int baseJump = Math.Min(cycle.Length, jumps);
            int baseTotalRt = 0;
            long baseNativeMem = 0, baseManagedMem = 0;
            int endTotalRt = 0;
            long endNativeMem = 0, endManagedMem = 0;
            for (int j = 1; j <= jumps; j++)
            {
                int target = cycle[(j - 1) % cycle.Length];
                double readyLimit = Time.realtimeSinceStartupAsDouble + 12.0;
                while (!late() && Time.realtimeSinceStartupAsDouble < readyLimit
                    && host.Game!.MapJumpRefusal(target, 0) != null)
                    yield return null;
                if (!host.Game!.RequestMapJump(target, 0))
                {
                    ok = false;
                    _report.AppendLine($"  FAIL: jump {j} to map {target} refused: {host.Game.LastError}");
                    break;
                }
                double stepLimit = Time.realtimeSinceStartupAsDouble + 30.0;
                var stepGate = new WarpWait.ControlOrGrace(); // B309 review: control as before, else the grace
                while (!late() && Time.realtimeSinceStartupAsDouble < stepLimit
                    && !(stepGate.Step(host, target, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 } && foliage.Ready))
                    yield return null;
                if (late() || Time.realtimeSinceStartupAsDouble >= stepLimit)
                {
                    ok = false;
                    _report.AppendLine($"  FAIL: jump {j} to map {target} timed out ({Where(host)}, ready={foliage.Ready})");
                    break;
                }
                for (int f = 0; f < 3; f++) yield return null;
                long ju0 = host.View.Current?.Update ?? 0;
                while (!late() && Time.realtimeSinceStartupAsDouble < stepLimit && (host.View.Current?.Update ?? 0) < ju0 + 4)
                    yield return null;
                CountPathRenderTextures(out int totRt, out int pRt, out int tRt);
                if (pRt != foliage.PathUniqueBaked || tRt > 1)
                {
                    ok = false;
                    _report.AppendLine(FormattableString.Invariant(
                        $"  FAIL: jump {j} ({StateView3D.Instance?.MapLevel}): pathRts={pRt} != baked={foliage.PathUniqueBaked}, tempRts={tRt}"));
                }
                if (j == baseJump || j == jumps || j <= 4)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    long natMem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                    long manMem = GC.GetTotalMemory(true);
                    if (j == baseJump) { baseTotalRt = totRt; baseNativeMem = natMem; baseManagedMem = manMem; }
                    if (j == jumps) { endTotalRt = totRt; endNativeMem = natMem; endManagedMem = manMem; }
                    _report.AppendLine(
                        FormattableString.Invariant($"  jump {j:00}/{jumps} ({StateView3D.Instance?.MapLevel}): totalRT={totRt} pathRT={pRt} (baked={foliage.PathUniqueBaked}/{foliage.PathMaterials}m) tempRT={tRt} ")
                        + FormattableString.Invariant($"indoor={foliage.RoomIndoorFactor:F2} [sky={foliage.RoomHasSky}, ceil={foliage.RoomCeilingCoverage:F2}] bake={foliage.PathBakeMs:F1}ms ")
                        + FormattableString.Invariant($"alloc={natMem / (1024.0 * 1024.0):F1}MB gc={manMem / (1024.0 * 1024.0):F1}MB"));
                }
            }
            if (jumps >= baseJump)
            {
                int rtDelta = endTotalRt - baseTotalRt;
                double natDeltaMb = (endNativeMem - baseNativeMem) / (1024.0 * 1024.0);
                double gcDeltaMb = (endManagedMem - baseManagedMem) / (1024.0 * 1024.0);
                _report.AppendLine(FormattableString.Invariant(
                    $"  leak summary (jump {baseJump} -> {jumps}): totalRT delta={rtDelta:+#;-#;0}, native alloc delta={natDeltaMb:+0.0;-0.0;0.0}MB, gc delta={gcDeltaMb:+0.0;-0.0;0.0}MB"));
                if (rtDelta > 2)
                {
                    ok = false;
                    _report.AppendLine($"  FAIL: RenderTexture count grew by {rtDelta} across {jumps - baseJump} room changes");
                }
            }

            // 4. Disable PathDetail and jump once -> verify 0 path RTs and 0 PathReliefTemp remain
            foliage.PathDetailOverride = false;
            int offTarget = host.View.Current?.World.Map == 108 ? startMap : 108;
            double offReady = Time.realtimeSinceStartupAsDouble + 12.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < offReady
                && host.Game!.MapJumpRefusal(offTarget, 0) != null)
                yield return null;
            if (host.Game!.RequestMapJump(offTarget, 0))
            {
                double offLimit = Time.realtimeSinceStartupAsDouble + 30.0;
                var offGate = new WarpWait.ControlOrGrace(); // B309 review: control as before, else the grace
                while (!late() && Time.realtimeSinceStartupAsDouble < offLimit
                    && !(offGate.Step(host, offTarget, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 } && foliage.Ready))
                    yield return null;
                for (int f = 0; f < 3; f++) yield return null;
                CountPathRenderTextures(out int offTot, out int offPath, out int offTemp);
                _report.AppendLine(FormattableString.Invariant(
                    $"  path-off room change: totalRT={offTot} pathRT={offPath} tempRT={offTemp}"));
                if (offPath != 0 || offTemp != 0)
                {
                    ok = false;
                    _report.AppendLine($"  FAIL: leftover path RTs after PathDetail disabled (path={offPath}, temp={offTemp})");
                }
            }
            foliage.PathDetailOverride = null;
            verdict(ok);
        }

        /// <summary>
        /// Lane B179 (<c>--foliage-return-check</c>): verifies flora survives a battle return on a parked room
        /// (fails with <c>--flora-legacy-visibility</c>, passes with the visibility wait &amp; rebuild fix) and checks
        /// biome-appropriate kinds (zero ferns in open fields, ferns kept in forests).
        /// </summary>
        private IEnumerator BattleReturnCheck(GameHost host, FoliageRuntime foliage, Func<bool> late, Action<bool> verdict)
        {
            bool ok = true;
            while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
            if (late()) { _report.AppendLine("  FAIL: timed out before initial settle"); verdict(false); yield break; }
            for (int i = 0; i < 8; i++) yield return null;

            string startLevel = StateView3D.Instance!.MapLevel;
            int preGround = foliage.GroundParts;
            int preBlades = foliage.Blades;
            int preCover = foliage.CoverCount;
            int preBushes = foliage.BushCount;
            int preDetail = foliage.DetailCount;
            int preFerns = foliage.TotalFerns;
            var biome = foliage.RoomBiome;
            _report.AppendLine(FormattableString.Invariant(
                $"battle-return pre ({startLevel}, {biome}): ground={preGround}, blades={preBlades}, cover={preCover} ({foliage.CoverFerns}f/{foliage.CoverTallTufts}t/{foliage.CoverClovers}c), bushes={preBushes} ({foliage.BushFerns}f/{foliage.BushGrassClumps}g), detail={preDetail} ({foliage.DetailFlowers}fl/{foliage.DetailSeedHeads}sd), jointFerns={foliage.JointFernCount}"));
            if (biome == Flora.FloraBiome.Field && preFerns > 0)
            {
                ok = false;
                _report.AppendLine($"  FAIL: open field room {startLevel} generated {preFerns} fern(s)");
            }
            yield return Shot(Path.Combine(_dir, "return-pre-remastered.png"), t => Destroy(t));

            // Launch a battle (default 3,0,0 works from any field devsave; override with --battle=F,G,N)
            int bf = 3, bg = 0, bn = 0;
            if (GameSettings.Arg("battle") is { Length: > 0 } bArg)
            {
                var bp = bArg.Split(',');
                if (bp.Length == 3 && int.TryParse(bp[0], out int f) && int.TryParse(bp[1], out int g) && int.TryParse(bp[2], out int n))
                { bf = f; bg = g; bn = n; }
            }
            if (!host.Game!.RequestBattle(bf, bg, bn))
            {
                _report.AppendLine($"  FAIL: RequestBattle({bf},{bg},{bn}) refused: {host.Game.LastError}");
                verdict(false);
                yield break;
            }
            double battleStartLimit = Time.realtimeSinceStartupAsDouble + 30.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < battleStartLimit && host.View.Current?.World.Battle != true)
                yield return null;
            if (host.View.Current?.World.Battle != true)
            {
                _report.AppendLine($"  FAIL: timed out entering battle ({Where(host)})");
                verdict(false);
                yield break;
            }
            // Let the battle initialize until the battle menu is up (or ~3 s), then win it cleanly and confirm through
            // Battle Results (BattleEnd.Open stays true even after returning to the field map until confirmed closed).
            double battleMenuLimit = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < battleMenuLimit)
            {
                if (host.View.Current is { Menus: { BattleWindow: > 0 } }) break;
                yield return null;
            }
            host.Game.RequestBattleWin();
            double winSentAt = Time.realtimeSinceStartupAsDouble;
            double nextTap = winSentAt + 0.4;
            double returnLimit = winSentAt + 45.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < returnLimit)
            {
                var cur = host.View.Current;
                if (cur != null && !cur.World.Battle && cur.World.PlayerControl && !cur.Menus.BattleEnd.Open
                    && cur.Menus.MainMask == 0 && Settled(host) && StateView3D.Instance?.MapLevel == startLevel)
                    break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (cur != null && cur.World.Battle && cur.Menus.BattleWindow != 0 && !cur.Menus.BattleEnd.Open && now - winSentAt > 3.0)
                {
                    host.Game.RequestBattleWin();
                    winSentAt = now;
                }
                else if (cur != null && (cur.World.Battle || cur.Menus.BattleEnd.Open || cur.Menus.MainMask != 0 || !cur.World.PlayerControl) && now >= nextTap)
                {
                    host.TapUpdates(0x1c, 2);
                    nextTap = now + 0.35;
                }
                yield return null;
            }

            while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
            if (late() || StateView3D.Instance?.MapLevel != startLevel)
            {
                _report.AppendLine($"  FAIL: timed out returning to {startLevel} ({Where(host)})");
                verdict(false);
                yield break;
            }
            // Allow any visibility-triggered rebuild after Battle Results closes to start and finish cleanly.
            for (int i = 0; i < 20; i++) yield return null;
            while (!late() && !foliage.Ready) yield return null;
            for (int i = 0; i < 6; i++) yield return null;

            int postGround = foliage.GroundParts;
            int postBlades = foliage.Blades;
            int postCover = foliage.CoverCount;
            int postBushes = foliage.BushCount;
            int postDetail = foliage.DetailCount;
            int passBefore = foliage.FloraPassFrames;
            for (int i = 0; i < 6; i++) yield return null;
            int passAfter = foliage.FloraPassFrames;
            _report.AppendLine(FormattableString.Invariant(
                $"battle-return post ({startLevel}, {foliage.RoomBiome}): ground={postGround}, blades={postBlades}, cover={postCover} ({foliage.CoverFerns}f/{foliage.CoverTallTufts}t/{foliage.CoverClovers}c), bushes={postBushes} ({foliage.BushFerns}f/{foliage.BushGrassClumps}g), detail={postDetail}, visRebuilds={foliage.VisibilityRebuilds}, passDelta={passAfter - passBefore}"));

            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            for (int i = 0; i < 4; i++) yield return null;
            Texture2D? postRem = null, postCls = null;
            foliage.Apply(true, true, true);
            yield return null;
            yield return Shot(Path.Combine(_dir, "return-post-remastered.png"), t => postRem = t);
            foliage.Apply(false, false, false);
            yield return null;
            yield return Shot(Path.Combine(_dir, "return-post-classic.png"), t => postCls = t);
            foliage.Apply(true, true, true);
            GameStateView.Frozen = false;
            host.HoldPause(this, false);
            long diff = DiffPixels(postRem, postCls);
            if (postRem != null) Destroy(postRem);
            if (postCls != null) Destroy(postCls);
            _report.AppendLine($"  battle-return post remastered-vs-classic diff: {diff} px");

            if (preGround == 0) { ok = false; _report.AppendLine($"  FAIL: starting room {startLevel} had 0 ground parts before battle"); }
            if (preGround > 0 && postGround == 0) { ok = false; _report.AppendLine("  FAIL: ground parts dropped to 0 after battle return"); }
            if (preBlades > 0 && postBlades == 0) { ok = false; _report.AppendLine("  FAIL: grass blades dropped to 0 after battle return"); }
            if (preCover > 0 && postCover == 0) { ok = false; _report.AppendLine("  FAIL: ground cover dropped to 0 after battle return"); }
            if (preBushes > 0 && postBushes == 0) { ok = false; _report.AppendLine("  FAIL: bushes/grass-clumps dropped to 0 after battle return"); }
            if (foliage.RoomBiome == Flora.FloraBiome.Field && foliage.TotalFerns > 0) { ok = false; _report.AppendLine($"  FAIL: post-battle open field generated {foliage.TotalFerns} fern(s)"); }
            if (preBlades + preCover + preBushes > 0 && passAfter <= passBefore) { ok = false; _report.AppendLine("  FAIL: FloraDrawPass did not draw after battle return"); }
            if (preBlades + preCover + preBushes > 0 && diff < 1000) { ok = false; _report.AppendLine($"  FAIL: post-battle picture matches Classic ({diff} px diff)"); }
            verdict(ok);
        }

        /// <summary>
        /// Lane B179 (<c>--foliage-cutscene-check</c>): walks north on Mi'ihen Highroad (<c>--devsave=32</c>) to
        /// trigger a real cutscene (<c>PlayerControl == false</c>), verifies flora is actively drawn during the
        /// cutscene (capturing Remastered vs Classic stills), advances through the cutscene (and any scripted tutorial
        /// battle), and verifies flora remains intact on return to the field.
        /// </summary>
        private IEnumerator CutsceneCheck(GameHost host, FoliageRuntime foliage, Func<bool> late, Action<bool> verdict)
        {
            bool ok = true;
            while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
            if (late()) { _report.AppendLine("  FAIL: timed out before initial settle"); verdict(false); yield break; }
            for (int i = 0; i < 6; i++) yield return null;

            string startLevel = StateView3D.Instance!.MapLevel;
            int preBlades = foliage.Blades, preCover = foliage.CoverCount;
            _report.AppendLine(FormattableString.Invariant(
                $"cutscene start ({startLevel}, {foliage.RoomBiome}): ground={foliage.GroundParts}, blades={preBlades}, cover={preCover} ({foliage.CoverFerns}f/{foliage.CoverTallTufts}t/{foliage.CoverClovers}c), bushes={foliage.BushCount} ({foliage.BushFerns}f/{foliage.BushGrassClumps}g), detail={foliage.DetailCount} ({foliage.DetailFlowers}fl/{foliage.DetailSeedHeads}sd)"));

            // Step right onto the center of the Highroad (clear of the Save Sphere / stone pillar at devsave=32),
            // then walk forward (UpArrow) until a cutscene takes control (PlayerControl == false).
            int up = ScanCode.Of(UnityEngine.InputSystem.Key.UpArrow)!.Value;
            int right = ScanCode.Of(UnityEngine.InputSystem.Key.RightArrow)!.Value;
            host.Capture(this, true);
            host.Game!.ScanInput(right, true);
            double stepRightUntil = Time.realtimeSinceStartupAsDouble + 1.0;
            while (!late() && Time.realtimeSinceStartupAsDouble < stepRightUntil
                && host.View.Current is { World: { PlayerControl: true, MapChange: false, Battle: false } })
                yield return null;
            host.Game.ScanInput(right, false);
            host.Game.ScanInput(up, true);
            double walkLimit = Time.realtimeSinceStartupAsDouble + 35.0;
            double lastMove = Time.realtimeSinceStartupAsDouble;
            Vector3? lastPos = null;
            bool enteredCutscene = false;
            bool dodgingRight = false;
            double dodgeUntil = 0;
            while (!late() && Time.realtimeSinceStartupAsDouble < walkLimit)
            {
                var cur = host.View.Current;
                if (cur != null && !cur.World.PlayerControl && !cur.World.MapChange && !cur.World.Battle)
                {
                    enteredCutscene = true;
                    break;
                }
                double now = Time.realtimeSinceStartupAsDouble;
                if (dodgingRight && now >= dodgeUntil)
                {
                    dodgingRight = false;
                    host.Game.ScanInput(right, false);
                }
                if (Player(host) is { } pos)
                {
                    if (lastPos == null || (pos - lastPos.Value).sqrMagnitude > .25f) { lastPos = pos; lastMove = now; }
                    else if (!dodgingRight && now - lastMove > 1.2 && now - lastMove < 3.0)
                    {
                        dodgingRight = true;
                        dodgeUntil = now + 0.6;
                        host.Game.ScanInput(right, true);
                    }
                    else if (now - lastMove > 6.0)
                    {
                        _report.AppendLine($"  FAIL: leader stood still for 6 s at {pos} before reaching a cutscene");
                        ok = false;
                        break;
                    }
                }
                yield return null;
            }
            if (dodgingRight) host.Game.ScanInput(right, false);
            host.Game.ScanInput(up, false);
            if (!enteredCutscene)
            {
                host.Capture(this, false);
                _report.AppendLine($"  FAIL: did not trigger a cutscene on {startLevel} ({Where(host)})");
                verdict(false);
                yield break;
            }

            // Let the cutscene camera settle for ~1.5 s (while still !PlayerControl and !Battle), then measure & capture.
            double camSettle = Time.realtimeSinceStartupAsDouble + 1.5;
            while (!late() && Time.realtimeSinceStartupAsDouble < camSettle
                && host.View.Current is { World: { PlayerControl: false, Battle: false } })
                yield return null;

            int cutPass0 = foliage.FloraPassFrames;
            for (int i = 0; i < 6; i++) yield return null;
            int cutPass1 = foliage.FloraPassFrames;
            bool stillCutscene = host.View.Current is { World: { PlayerControl: false, Battle: false } };
            _report.AppendLine(FormattableString.Invariant(
                $"cutscene active ({StateView3D.Instance?.MapLevel}, ctrl={host.View.Current?.World.PlayerControl}, battle={host.View.Current?.World.Battle}, ready={foliage.Ready}): ground={foliage.GroundParts}, blades={foliage.Blades}, cover={foliage.CoverCount}, bushes={foliage.BushCount}, detail={foliage.DetailCount}, passDelta={cutPass1 - cutPass0}"));

            host.HoldPause(this, true);
            GameStateView.Frozen = true;
            for (int i = 0; i < 4; i++) yield return null;
            Texture2D? cutRem = null, cutCls = null;
            foliage.Apply(true, true, true);
            yield return null;
            yield return Shot(Path.Combine(_dir, "cutscene-remastered.png"), t => cutRem = t);
            foliage.Apply(false, false, false);
            yield return null;
            yield return Shot(Path.Combine(_dir, "cutscene-classic.png"), t => cutCls = t);
            foliage.Apply(true, true, true);
            GameStateView.Frozen = false;
            host.HoldPause(this, false);
            long cutDiff = DiffPixels(cutRem, cutCls);
            if (cutRem != null) Destroy(cutRem);
            if (cutCls != null) Destroy(cutCls);
            _report.AppendLine($"  cutscene remastered-vs-classic diff: {cutDiff} px (stillCutscene={stillCutscene})");

            if (!stillCutscene) { ok = false; _report.AppendLine("  FAIL: cutscene ended before cutscene flora capture"); }
            if (foliage.Blades == 0 || foliage.CoverCount == 0) { ok = false; _report.AppendLine("  FAIL: no flora active during cutscene"); }
            if (foliage.RoomBiome == Flora.FloraBiome.Field && foliage.TotalFerns > 0) { ok = false; _report.AppendLine($"  FAIL: cutscene open field generated {foliage.TotalFerns} fern(s)"); }
            if (cutPass1 <= cutPass0) { ok = false; _report.AppendLine("  FAIL: FloraDrawPass did not draw during cutscene"); }
            if (cutDiff < 1000) { ok = false; _report.AppendLine($"  FAIL: cutscene picture matches Classic ({cutDiff} px diff)"); }

            // Advance through the cutscene (and win any tutorial battle it enters) until PlayerControl returns with all menus closed.
            double endLimit = Time.realtimeSinceStartupAsDouble + 90.0;
            double nextTap = 0;
            double winSentAt = -10.0;
            bool wonBattle = false;
            bool returnedToField = false;
            host.Capture(this, false);
            while (!late() && Time.realtimeSinceStartupAsDouble < endLimit)
            {
                var cur = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                if (cur != null && cur.World.Battle && cur.Menus.BattleWindow != 0 && !cur.Menus.BattleEnd.Open && now - winSentAt > 3.0)
                {
                    wonBattle = true;
                    host.Game.RequestBattleWin();
                    winSentAt = now;
                }
                if (cur != null && !cur.World.Battle && cur.World.PlayerControl && !cur.Menus.BattleEnd.Open
                    && cur.Menus.MainMask == 0 && Settled(host))
                {
                    returnedToField = true;
                    break;
                }
                if (now >= nextTap)
                {
                    host.TapUpdates(0x1c, 2);
                    nextTap = now + 0.30;
                }
                yield return null;
            }
            if (!returnedToField)
            {
                _report.AppendLine($"  FAIL: timed out returning to field after cutscene ({Where(host)})");
                verdict(false);
                yield break;
            }

            while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
            for (int i = 0; i < 20; i++) yield return null;
            while (!late() && !foliage.Ready) yield return null;
            int postPass0 = foliage.FloraPassFrames;
            for (int i = 0; i < 6; i++) yield return null;
            int postPass1 = foliage.FloraPassFrames;
            _report.AppendLine(FormattableString.Invariant(
                $"post-cutscene field ({StateView3D.Instance?.MapLevel}, {foliage.RoomBiome}, wonBattle={wonBattle}): ground={foliage.GroundParts}, blades={foliage.Blades}, cover={foliage.CoverCount}, bushes={foliage.BushCount}, detail={foliage.DetailCount}, visRebuilds={foliage.VisibilityRebuilds}, passDelta={postPass1 - postPass0}"));
            yield return Shot(Path.Combine(_dir, "post-cutscene-field-remastered.png"), t => Destroy(t));
            if (foliage.GroundParts == 0 || foliage.Blades == 0 || foliage.CoverCount == 0)
            {
                ok = false;
                _report.AppendLine("  FAIL: flora lost after returning from cutscene/battle to the field");
            }
            if (foliage.RoomBiome == Flora.FloraBiome.Field && foliage.TotalFerns > 0)
            {
                ok = false;
                _report.AppendLine($"  FAIL: post-cutscene open field generated {foliage.TotalFerns} fern(s)");
            }
            if (postPass1 <= postPass0)
            {
                ok = false;
                _report.AppendLine("  FAIL: FloraDrawPass did not draw after returning from cutscene");
            }
            verdict(ok);
        }

        /// <summary>
        /// Lane B427 (<c>--foliage-after-battle=win|flee|auto|retry|all</c>, optional <c>--foliage-jump=MAP[,ENT]</c>,
        /// <c>--battle=F,G,N</c>, <c>--foliage-speed=S</c>, <c>--foliage-battle-cost=S</c>): verifies that returning
        /// from a battle shows the same Remastered foliage, grass, flora and moss from the very first uncovered frame,
        /// with zero pop-in and zero late visibility rebuilds. Fails on pre-B427 code.
        /// </summary>
        private IEnumerator AfterBattleCheck(GameHost host, FoliageRuntime foliage, string modesSpec, Func<bool> late, Action<bool> verdict)
        {
            const int confirmKey = 0x1c, rightKey = 0xcd, downKey = 0xd0, startKey = 0x30, powerupKey = 0x3c, autoBattleKey = 0x3e;
            const int titleMap = 0x17, openingMap = 0x15d;
            var inv = CultureInfo.InvariantCulture;
            bool ok = true;
            var stall = new SelfTestProgress("FoliageAfterBattle");

            // Optional direct map jump (--foliage-jump=MAP[,ENT], e.g. 69,2 for bsil07 from devsave=10).
            if (GameSettings.Arg("foliage-jump") is { Length: > 0 } jumpSpec)
            {
                while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
                if (late()) { _report.AppendLine($"  FAIL: timed out before jump ({Where(host)})"); verdict(false); yield break; }
                long u0 = host.View.Current?.Update ?? 0;
                while (!late() && (host.View.Current?.Update ?? 0) < u0 + 6) yield return null;
                var jParts = jumpSpec.Split(',');
                int targetMap = 0, entrance = 0;
                bool okMap = ParseMapNum(jParts[0], out targetMap);
                bool okEnt = jParts.Length < 2 || ParseMapNum(jParts[1], out entrance);
                if (!okMap || !okEnt) { _report.AppendLine("  FAIL: --foliage-jump takes MAP[,ENTRANCE]"); verdict(false); yield break; }
                double jumpReadyLimit = Time.realtimeSinceStartupAsDouble + 12.0;
                while (!late() && Time.realtimeSinceStartupAsDouble < jumpReadyLimit
                    && host.Game!.MapJumpRefusal(targetMap, entrance) != null)
                    yield return null;
                if (!host.Game!.RequestMapJump(targetMap, entrance))
                { _report.AppendLine($"  FAIL: jump to map 0x{targetMap:x} refused: {host.Game.LastError}"); verdict(false); yield break; }
                var jumpGate = new WarpWait.ControlOrGrace();
                while (!late() && !(jumpGate.Step(host, targetMap, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 }))
                    yield return null;
                if (late()) { _report.AppendLine($"  FAIL: timed out waiting for map 0x{targetMap:x} ({Where(host)})"); verdict(false); yield break; }
            }

            while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
            if (late()) { _report.AppendLine($"  FAIL: timed out before initial settle ({Where(host)})"); verdict(false); yield break; }
            for (int i = 0; i < 10; i++) yield return null;

            string startLevel = StateView3D.Instance!.MapLevel;
            int startMap = host.View.Current!.World.Map;
            int bf = 3, bg = 0, bn = 0;
            if (GameSettings.Arg("battle") is { Length: > 0 } bArg)
            {
                var bp = bArg.Split(',');
                if (bp.Length == 3 && int.TryParse(bp[0], out int f) && int.TryParse(bp[1], out int g) && int.TryParse(bp[2], out int n))
                { bf = f; bg = g; bn = n; }
            }
            double explicitSpeed = 0;
            if (GameSettings.Arg("foliage-speed") is { Length: > 0 } spArg
                && double.TryParse(spArg, NumberStyles.Float, inv, out double sp) && sp > 0)
                explicitSpeed = sp;
            int battleCostSeconds = GameSettings.Int("foliage-battle-cost", 0);
            int stripTarget = Math.Max(12, GameSettings.Int("foliage-strip-frames", 48));
            bool expectCold = GameSettings.Flag("foliage-expect-cold");

            var modes = new List<string>();
            foreach (var raw in modesSpec.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string m = raw.Trim().ToLowerInvariant();
                if (m == "all") { modes.Add("win"); modes.Add("flee"); modes.Add("auto"); modes.Add("retry"); }
                else if (m.Length > 0) modes.Add(m);
            }
            if (modes.Count == 0) modes.Add("win");

            _report.AppendLine(FormattableString.Invariant(
                $"after-battle start: room={startLevel} (map {startMap}, biome {foliage.RoomBiome}, look={(LiveLook.Classic ? "classic" : "remastered")}), battle={bf},{bg},{bn}, modes={string.Join(",", modes)}"));

            bool costMeasured = false;
            for (int mi = 0; mi < modes.Count && !late(); mi++)
            {
                string mode = modes[mi];
                string tag = $"{mi:00}-{mode}";
                if (mode == "leak20")
                {
                    bool leakOk = false;
                    yield return BattleLeak20Check(host, foliage, startLevel, bf, bg, bn, explicitSpeed > 0 ? explicitSpeed : 4.0, late, r => leakOk = r);
                    if (!leakOk) ok = false;
                    continue;
                }
                while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
                if (late() || StateView3D.Instance?.MapLevel != startLevel)
                { ok = false; _report.AppendLine($"  FAIL [{tag}]: did not settle on {startLevel} before battle ({Where(host)})"); break; }
                for (int i = 0; i < 8; i++) yield return null;

                bool classicStart = LiveLook.Classic;
                int prePlants = foliage.Plants;
                int preGround = foliage.GroundParts;
                int preBlades = foliage.Blades;
                int preCover = foliage.CoverCount;
                int preBushes = foliage.BushCount;
                int preMoss = foliage.MossMaterials;
                int preDetail = foliage.DetailCount;
                int preJoints = foliage.JointPlantCount;
                int preVines = foliage.VineCount;
                int preUnderwater = foliage.UnderwaterCount;
                int preGenerated = preCover + preBushes + preDetail + preJoints + preVines + preUnderwater;
                _report.AppendLine(FormattableString.Invariant(
                    $"  [{tag}] pre ({startLevel}, {(classicStart ? "classic" : "remastered")}): plants={prePlants}, ground={preGround}, blades={preBlades}, cover={preCover}, bushes={preBushes}, moss={preMoss}, detail={preDetail}, joints={preJoints}, vines={preVines}, uw={preUnderwater}"));
                if (!classicStart && prePlants + preBlades + preCover + preBushes + preMoss == 0)
                { ok = false; _report.AppendLine($"  FAIL [{tag}]: starting room {startLevel} has no foliage/flora"); continue; }

                yield return Shot(Path.Combine(_dir, $"{tag}-pre-{(classicStart ? "classic" : "remastered")}.png"), t => Destroy(t));

                // For game-over retry, write a fresh Anywhere quick save on this room, then trigger AtelJumpGameOver
                // (SavesTestHook(1), which runs from field free control) -> Opening -> Title -> Load quick save.
                bool sawParkedInBattle = false;
                bool evictedInBattle = false;
                bool switchedF7InBattle = false;
                if (mode == "retry")
                {
                    var ui = UI.Ui.Instance;
                    if (ui == null) { ok = false; _report.AppendLine($"  FAIL [{tag}]: Ui.Instance is null"); continue; }
                    double saveWait = Time.realtimeSinceStartupAsDouble + 10.0;
                    while (!late() && Time.realtimeSinceStartupAsDouble < saveWait && (ui.SaveBusy || host.Game!.SaveAvailability != 1))
                        yield return null;
                    ui.SaveHere(host.Game!);
                    if (!ui.SaveBusy)
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: quick save refused ({host.Game!.LastError})"); continue; }
                    double savingLimit = Time.realtimeSinceStartupAsDouble + 15.0;
                    while (!late() && Time.realtimeSinceStartupAsDouble < savingLimit && ui.SaveBusy) yield return null;
                    if (ui.SaveBusy || ui.SaveLibrary.Read().FindAll(e => !e.Stock).Count == 0)
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: quick save did not complete"); continue; }
                    for (int i = 0; i < 6; i++) yield return null;
                    if (!host.Game!.SavesTestHook(1))
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: AtelJumpGameOver refused: {host.Game.LastError}"); continue; }
                    double leaveLimit = Time.realtimeSinceStartupAsDouble + 30.0;
                    while (!late() && Time.realtimeSinceStartupAsDouble < leaveLimit && StateView3D.Instance?.MapLevel == startLevel)
                        yield return null;
                    if (StateView3D.Instance?.MapLevel == startLevel)
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: AtelJumpGameOver did not leave {startLevel}"); continue; }
                }
                else
                {
                    // For load-during-battle mode, write a fresh quick save on startLevel before entering battle.
                    Saves.SaveEntry? loadTarget = null;
                    if (mode == "load")
                    {
                        var ui = UI.Ui.Instance;
                        if (ui == null) { ok = false; _report.AppendLine($"  FAIL [{tag}]: Ui.Instance is null"); continue; }
                        double saveWait = Time.realtimeSinceStartupAsDouble + 10.0;
                        while (!late() && Time.realtimeSinceStartupAsDouble < saveWait && (ui.SaveBusy || host.Game!.SaveAvailability != 1))
                            yield return null;
                        ui.SaveHere(host.Game!);
                        if (!ui.SaveBusy)
                        { ok = false; _report.AppendLine($"  FAIL [{tag}]: quick save refused ({host.Game!.LastError})"); continue; }
                        double savingLimit = Time.realtimeSinceStartupAsDouble + 15.0;
                        while (!late() && Time.realtimeSinceStartupAsDouble < savingLimit && ui.SaveBusy) yield return null;
                        var userSaves = ui.SaveLibrary.Read().FindAll(e => !e.Stock);
                        if (ui.SaveBusy || userSaves.Count == 0)
                        { ok = false; _report.AppendLine($"  FAIL [{tag}]: quick save did not complete"); continue; }
                        loadTarget = userSaves[0];
                        for (int i = 0; i < 6; i++) yield return null;
                    }

                    // Configure speed and boosters for battle modes.
                    double runSpeed = explicitSpeed > 0 ? explicitSpeed : (mode == "auto" ? 3.0 : 1.0);
                    host.Game!.SetSpeed(runSpeed);
                    if (mode == "auto")
                    {
                        if (host.View.Current is { Boosters: { Powerup: false } }) { host.Tap(powerupKey); for (int i = 0; i < 6; i++) yield return null; }
                        if (host.View.Current is { Boosters: { AutoBattle: false } }) { host.Tap(autoBattleKey); for (int i = 0; i < 6; i++) yield return null; }
                    }
                    else
                    {
                        if (host.View.Current is { Boosters: { AutoBattle: true } }) { host.Tap(autoBattleKey); for (int i = 0; i < 6; i++) yield return null; }
                    }

                    if (!host.Game.RequestBattle(bf, bg, bn))
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: RequestBattle({bf},{bg},{bn}) refused: {host.Game.LastError}"); continue; }

                    double battleStartLimit = Time.realtimeSinceStartupAsDouble + 30.0;
                    while (!late() && Time.realtimeSinceStartupAsDouble < battleStartLimit
                        && !(host.View.Current is { World: { Battle: true } } && StateView3D.Instance is { MapLevel: var ml } && ml.StartsWith("/btlmap/", StringComparison.Ordinal)))
                        yield return null;
                    if (host.View.Current?.World.Battle != true || StateView3D.Instance?.MapLevel.StartsWith("/btlmap/", StringComparison.Ordinal) != true)
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: timed out entering battle ({Where(host)})"); continue; }
                    for (int i = 0; i < 3; i++) yield return null;
                    sawParkedInBattle = foliage.ParkedForBattle;

                    if (mode == "f7")
                    {
                        if (!LiveLook.Pinned)
                        {
                            LiveLook.Set(true, "after-battle-f7");
                            switchedF7InBattle = true;
                            for (int i = 0; i < 4; i++) yield return null;
                            evictedInBattle = !foliage.ParkedForBattle;
                            CountFoliageResources(out int f7Meshes, out int f7Mats, out int f7PathRt, out int f7TmpRt);
                            _report.AppendLine(FormattableString.Invariant(
                                $"  [{tag}] after F7 in battle: parked={foliage.ParkedForBattle}, foliageMeshes={f7Meshes}, foliageMats={f7Mats}, pathRT={f7PathRt}, tempRT={f7TmpRt}"));
                            if (!evictedInBattle || f7Meshes != 0 || f7Mats != 0 || f7PathRt != 0 || f7TmpRt != 0)
                            { ok = false; _report.AppendLine($"  FAIL [{tag}]: F7 in battle did not evict parked foliage resources (parked={foliage.ParkedForBattle}, meshes={f7Meshes}, mats={f7Mats}, pathRT={f7PathRt}, tempRT={f7TmpRt})"); }
                        }
                        else
                        { ok = false; _report.AppendLine($"  FAIL [{tag}]: F7 mode requires switchable look (omit --look=)"); }
                    }
                    else if (mode == "load" && loadTarget != null)
                    {
                        var ui = UI.Ui.Instance;
                        if (ui == null || !ui.LoadSave(loadTarget))
                        { ok = false; _report.AppendLine($"  FAIL [{tag}]: LoadSave during battle refused"); continue; }
                        for (int i = 0; i < 4; i++) yield return null;
                        evictedInBattle = !foliage.ParkedForBattle;
                        CountFoliageResources(out int ldMeshes, out int ldMats, out int ldPathRt, out int ldTmpRt);
                        _report.AppendLine(FormattableString.Invariant(
                            $"  [{tag}] after LoadSave in battle: parked={foliage.ParkedForBattle}, loadActive={Saves.LoadCover.Rule.Active}, foliageMeshes={ldMeshes}, foliageMats={ldMats}, pathRT={ldPathRt}, tempRT={ldTmpRt}"));
                        if (!evictedInBattle || ldMeshes != 0 || ldMats != 0 || ldPathRt != 0 || ldTmpRt != 0)
                        { ok = false; _report.AppendLine($"  FAIL [{tag}]: LoadSave during battle did not evict parked foliage resources"); }
                    }

                    // Optional battle cost measurement (measures CPU main-work, render, GPU, memory and RTs while in battle).
                    if (battleCostSeconds > 0 && !costMeasured)
                    {
                        costMeasured = true;
                        double bSettle = Time.realtimeSinceStartupAsDouble + 1.0;
                        while (!late() && Time.realtimeSinceStartupAsDouble < bSettle && host.View.Current?.World.Battle == true) yield return null;
                        yield return MeasureBattleCost(host, tag, battleCostSeconds);
                    }
                }

                // Drive the requested exit from battle / game-over until StateView3D switches back to startLevel.
                bool leftStartRoom = true;
                double driveStart = Time.realtimeSinceStartupAsDouble;
                double driveLimit = driveStart + (mode == "retry" || mode == "load" ? 90.0 : 50.0);
                double nextTap = driveStart + 0.35;
                double winSentAt = -10.0;
                bool loadAccepted = false;
                uint fleeTapAt = 0;
                double enterBattleAt = driveStart;

                while (!late() && Time.realtimeSinceStartupAsDouble < driveLimit)
                {
                    var cur = host.View.Current;
                    var world = StateView3D.Instance;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (cur != null && stall.Check(now, $"after-battle {tag} drive", cur.Update, 15.0, $"battle exit ({mode})"))
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: {stall.Message}"); break; }

                    if (mode == "load")
                    {
                        if (world != null && world.MapLevel == startLevel && !Saves.LoadCover.Rule.Asked
                            && !(cur != null && (cur.World.MapChange || cur.World.MapLoading || cur.World.SceneLoading)))
                            break;
                    }
                    else if (world != null && leftStartRoom && world.MapLevel == startLevel)
                        break;

                    if (mode == "win" || mode == "f7")
                    {
                        if (cur != null && cur.World.Battle && cur.Menus.BattleWindow != 0 && !cur.Menus.BattleEnd.Open && now - winSentAt > 3.0)
                        {
                            host.Game.RequestBattleWin();
                            winSentAt = now;
                        }
                        else if (cur != null && now >= nextTap && (cur.Menus.BattleEnd.Open || !cur.World.Battle || (now - enterBattleAt > 1.5 && winSentAt > 0)))
                        {
                            if (SelfTestInput.TapIfIdle(host, confirmKey, 2)) nextTap = now + 0.35;
                        }
                    }
                    else if (mode == "auto")
                    {
                        if (cur != null && now >= nextTap)
                        {
                            if (cur.World.Battle && !cur.Menus.BattleEnd.Open && !cur.Boosters.AutoBattle)
                            {
                                host.Tap(autoBattleKey);
                                nextTap = now + 0.35;
                            }
                            else if (cur.Menus.BattleEnd.Open && SelfTestInput.TapIfIdle(host, confirmKey, 2))
                            {
                                nextTap = now + 0.35;
                            }
                        }
                    }
                    else if (mode == "flee")
                    {
                        if (cur != null && cur.Menus.BattleEnd.Open && now >= nextTap)
                        {
                            if (SelfTestInput.TapIfIdle(host, confirmKey, 2)) nextTap = now + 0.35;
                        }
                        else if (cur != null && cur.World.Battle && !cur.Menus.BattleEnd.Open && now >= nextTap && unchecked(cur.Update - fleeTapAt) >= 6)
                        {
                            var m = cur.Menus;
                            var bdata = UI.Battle.BattleData.Shared;
                            var blist = bdata.View.List;
                            int press = 0;
                            if (cur.Boosters.AutoBattle) { host.Tap(autoBattleKey); nextTap = now + 0.3; }
                            else if (m.BattleTarget.Open) press = confirmKey;
                            else if (m.BattleWindow != 0 && bdata.View.ActingActor == UI.Battle.BattleView.NoActor)
                            {
                                bool onRight = blist.Open && UI.BattleMenuView.TabFor(m.BattleDepth, blist.Page) == UI.BattleMenuView.PageTab.Right;
                                if (!onRight) press = rightKey;
                                else if (blist.Count > 0)
                                {
                                    int want = -1;
                                    for (int i = 0; i < blist.Count; i++)
                                    {
                                        if (blist.Cells[i].Blank || blist.Cells[i].Locked) continue;
                                        string label = bdata.Text?.Kernel(blist.Cells[i].Id) ?? "";
                                        if (label.IndexOf("Escape", StringComparison.OrdinalIgnoreCase) >= 0) { want = i; break; }
                                    }
                                    if (want < 0) want = Math.Min(2, blist.Count - 1);
                                    int step = UI.Battle.CommandList.Step(blist.Cursor, want, blist.Columns, blist.Count);
                                    press = step != 0 ? step : confirmKey;
                                }
                                else press = rightKey;
                            }
                            if (press != 0 && SelfTestInput.TapIfIdle(host, press, 2))
                            {
                                fleeTapAt = cur.Update;
                                nextTap = now + 0.25;
                            }
                        }
                    }
                    else if (mode == "retry")
                    {
                        var ui = UI.Ui.Instance;
                        if (cur != null && ui != null && !loadAccepted)
                        {
                            if (cur.World.Map == openingMap && now >= nextTap)
                            {
                                if (SelfTestInput.TapIfIdle(host, startKey, 4)) nextTap = now + 0.7;
                            }
                            else if (ui.OwnedSaveKind == 1)
                            {
                                if (ui.OwnedSaves.SelectForTest(classic: false, stock: false, id: ""))
                                {
                                    ui.OwnedSaves.Submit();
                                    if (ui.OwnedSaves.Confirming)
                                    {
                                        ui.OwnedSaves.Accept();
                                        loadAccepted = true;
                                    }
                                }
                            }
                            else if (cur.World.Map == titleMap && host.Game.LoadAvailability == 1 && now >= nextTap)
                            {
                                int cursor = ui.Messages.TitleChoices.Cursor;
                                if (cursor >= 0)
                                {
                                    int key = cursor != 1 ? downKey : confirmKey;
                                    if (SelfTestInput.TapIfIdle(host, key, 4)) nextTap = now + 0.6;
                                }
                            }
                        }
                    }
                    yield return null;
                }

                if (StateView3D.Instance?.MapLevel != startLevel)
                {
                    ok = false;
                    _report.AppendLine($"  FAIL [{tag}]: did not return to {startLevel} ({Where(host)})");
                    continue;
                }

                // Frame-by-frame observation starting on the VERY FIRST frame startLevel is shown.
                var csvPath = Path.Combine(_dir, $"{tag}-frames.csv");
                var captures = new List<(int UncovIdx, int FrameIdx, float Fade, Texture2D Tex)>();
                Texture2D? firstBrightTex = null;
                int firstBrightUncov = -1, firstBrightFrame = -1;
                int uncoveredCount = 0;
                int uncoveredNotReady = 0;
                int uncoveredMissingFlora = 0;
                int returnNotReadyFrames = 0;
                int returnMissingFloraFrames = 0;
                int returnRevealHoldFrames = 0;
                int visRebuildsBeforeUncov = foliage.VisibilityRebuilds;
                int visRebuildsDuringUncov = 0;
                int passBeforeFirstUncov = foliage.FloraPassFrames;
                int passAfterFirstFewUncov = passBeforeFirstUncov;
                int totalFrames = 0;
                double returnT0 = Time.realtimeSinceStartupAsDouble;
                double nextConfirmTap = returnT0 + 0.25;
                int minUncovBlades = int.MaxValue, minUncovCover = int.MaxValue, minUncovMoss = int.MaxValue, minUncovPlants = int.MaxValue;

                using (var csv = new StreamWriter(csvPath) { AutoFlush = true })
                {
                    csv.WriteLine("frame,t_ms,update,fade,hold_black,results_open,load_shown,ctrl,ready,reveal_hold,vis_rebuilds,plants,ground,blades,cover,bushes,moss,joints,vines,pass_frames,vis_parts,tot_parts,uncovered");
                    while (!late() && (uncoveredCount < stripTarget || (firstBrightTex == null && uncoveredCount < 160)) && totalFrames < 520)
                    {
                        yield return new WaitForEndOfFrame();
                        var cur = host.View.Current;
                        var world = StateView3D.Instance;
                        if (world == null || world.MapLevel != startLevel) break;
                        double now = Time.realtimeSinceStartupAsDouble;
                        float fade = FoliageRuntime.FadeFilterAlpha(cur);
                        if (Effects.EffectsRuntime.Instance is { } fx)
                            fade = Mathf.Max(fade, FoliageRuntime.ScreenFadeCoverAlpha(fx.Fade.OverlayBlackAlpha, fx.Fade.Visible, fx.Fade.Blend, fx.Fade.Colour.a));
                        bool bEndOpen = cur?.Menus.BattleEnd.Open == true;
                        bool bEndClosing = bEndOpen && UI.ResultsBackdropCapture.IsClosingState(cur!.Menus.BattleEnd.State);
                        bool resultsOpen = FoliageBattlePark.IsInteractiveResults(
                            bEndOpen, bEndClosing, UI.Ui.Instance?.Battle?.End?.BackdropOpen == true, UI.Ui.Instance?.Battle?.End?.Covering == true);
                        bool loadShown = Setup.LoadingScreen.Instance is { Shown: true };
                        bool holdBlack = Effects.ScreenFilterView.HoldBlack;
                        bool covered = holdBlack || loadShown || resultsOpen || fade >= 0.90f;
                        bool uncovered = !covered;

                        if (resultsOpen && now >= nextConfirmTap && SelfTestInput.TapIfIdle(host, confirmKey, 2))
                            nextConfirmTap = now + 0.30;

                        int visParts = 0, totParts = world.MapParts.Count;
                        for (int pi = 0; pi < totParts; pi++)
                        {
                            var r = world.MapParts[pi].Renderer;
                            if (r != null && r.enabled && r.gameObject.activeInHierarchy) visParts++;
                        }

                        csv.WriteLine(string.Format(inv,
                            "{0},{1:F1},{2},{3:F3},{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17},{18},{19},{20},{21},{22}",
                            totalFrames, (now - returnT0) * 1000.0, cur?.Update ?? 0, fade,
                            holdBlack ? 1 : 0, resultsOpen ? 1 : 0, loadShown ? 1 : 0,
                            cur?.World.PlayerControl == true ? 1 : 0,
                            foliage.Ready ? 1 : 0, foliage.RevealHolding ? 1 : 0, foliage.VisibilityRebuilds,
                            foliage.Plants, foliage.GroundParts, foliage.Blades, foliage.CoverCount, foliage.BushCount,
                            foliage.MossMaterials, foliage.JointPlantCount, foliage.VineCount, foliage.FloraPassFrames,
                            visParts, totParts, uncovered ? 1 : 0));

                        bool missingNow = (prePlants > 0 && foliage.Plants < prePlants * 0.9)
                            || (preBlades > 0 && foliage.Blades < preBlades * 0.9)
                            || (preCover > 0 && foliage.CoverCount < preCover * 0.9)
                            || (preBushes > 0 && foliage.BushCount < preBushes * 0.9)
                            || (preMoss > 0 && foliage.MossMaterials < preMoss * 0.9)
                            || (preJoints > 0 && foliage.JointPlantCount < preJoints * 0.9)
                            || (preVines > 0 && foliage.VineCount < preVines * 0.9);
                        if (!foliage.Ready) returnNotReadyFrames++;
                        if (missingNow) returnMissingFloraFrames++;
                        if (foliage.RevealHolding) returnRevealHoldFrames++;

                        if (!uncovered)
                        {
                            visRebuildsBeforeUncov = foliage.VisibilityRebuilds;
                            passBeforeFirstUncov = foliage.FloraPassFrames;
                        }
                        else
                        {
                            if (!foliage.Ready) uncoveredNotReady++;
                            if (missingNow) uncoveredMissingFlora++;
                            if (foliage.Blades < minUncovBlades) minUncovBlades = foliage.Blades;
                            if (foliage.CoverCount < minUncovCover) minUncovCover = foliage.CoverCount;
                            if (foliage.MossMaterials < minUncovMoss) minUncovMoss = foliage.MossMaterials;
                            if (foliage.Plants < minUncovPlants) minUncovPlants = foliage.Plants;
                            if (foliage.VisibilityRebuilds > visRebuildsBeforeUncov)
                                visRebuildsDuringUncov = foliage.VisibilityRebuilds - visRebuildsBeforeUncov;
                            if (uncoveredCount == 2) passAfterFirstFewUncov = foliage.FloraPassFrames;

                            bool wantStrip = uncoveredCount == 0 || uncoveredCount == 1 || uncoveredCount == 2
                                || uncoveredCount == 4 || uncoveredCount == 8 || uncoveredCount == 16
                                || uncoveredCount == 32 || uncoveredCount == stripTarget - 1;
                            bool isFirstBright = firstBrightTex == null && fade < 0.08f;
                            if (wantStrip || isFirstBright)
                            {
                                var shot = CaptureRgb24();
                                if (wantStrip) captures.Add((uncoveredCount, totalFrames, fade, shot));
                                if (isFirstBright)
                                {
                                    firstBrightUncov = uncoveredCount;
                                    firstBrightFrame = totalFrames;
                                    if (wantStrip)
                                    {
                                        firstBrightTex = new Texture2D(shot.width, shot.height, TextureFormat.RGB24, false);
                                        firstBrightTex.SetPixels32(shot.GetPixels32());
                                        firstBrightTex.Apply();
                                    }
                                    else firstBrightTex = shot;
                                }
                            }
                            uncoveredCount++;
                        }
                        totalFrames++;
                    }
                }

                // Write captured frame strip PNGs now that timing-sensitive window has finished.
                for (int ci = 0; ci < captures.Count; ci++)
                {
                    var c = captures[ci];
                    string p = Path.Combine(_dir, $"{tag}-strip-u{c.UncovIdx:00}-f{c.FrameIdx:000}.png");
                    try { File.WriteAllBytes(p, c.Tex.EncodeToPNG()); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    { Debug.LogError($"ffx foliage check: strip {p} not written: {e.Message}"); }
                    Destroy(c.Tex);
                }
                if (firstBrightTex != null)
                {
                    string bp = Path.Combine(_dir, $"{tag}-first-bright-u{firstBrightUncov:00}-f{firstBrightFrame:000}.png");
                    try { File.WriteAllBytes(bp, firstBrightTex.EncodeToPNG()); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    { Debug.LogError($"ffx foliage check: first-bright {bp} not written: {e.Message}"); }
                }

                // Wait for any late rebuild to settle, then shoot frozen Remastered vs Classic references.
                bool classicNow = LiveLook.Classic;
                while (!late() && !foliage.Ready) yield return null;
                for (int i = 0; i < 6; i++) yield return null;
                host.HoldPause(this, true);
                GameStateView.Frozen = true;
                for (int i = 0; i < 4; i++) yield return null;
                Texture2D? postRem = null, postCls = null;
                if (classicNow)
                {
                    yield return Shot(Path.Combine(_dir, $"{tag}-post-classic.png"), t => postCls = t);
                }
                else
                {
                    foliage.Apply(true, true, true);
                    yield return null;
                    yield return Shot(Path.Combine(_dir, $"{tag}-post-remastered.png"), t => postRem = t);
                    foliage.Apply(false, false, false);
                    yield return null;
                    yield return Shot(Path.Combine(_dir, $"{tag}-post-classic.png"), t => postCls = t);
                    foliage.Apply(true, true, true);
                }
                GameStateView.Frozen = false;
                host.HoldPause(this, false);

                long settledRemVsClassic = !classicNow ? DiffPixels(postRem, postCls) : 0;
                long firstBrightVsClassic = firstBrightTex != null ? DiffPixels(firstBrightTex, postCls) : -1;
                long firstBrightVsRem = !classicNow && firstBrightTex != null ? DiffPixels(firstBrightTex, postRem) : -1;
                if (postRem != null) Destroy(postRem);
                if (postCls != null) Destroy(postCls);
                if (firstBrightTex != null) Destroy(firstBrightTex);

                int passDelta = passAfterFirstFewUncov - passBeforeFirstUncov;
                bool expectKept = !classicNow && !expectCold && mode != "retry" && mode != "f7" && mode != "load";
                _report.AppendLine(FormattableString.Invariant(
                    $"  [{tag}] post ({startLevel}, {(classicNow ? "classic" : "remastered")}): parkedInBattle={sawParkedInBattle}, returnNotReady={returnNotReadyFrames}f, returnMissing={returnMissingFloraFrames}f, returnHold={returnRevealHoldFrames}f, setupFrames={foliage.SetupFrames}, ")
                    + FormattableString.Invariant($"uncov={uncoveredCount}f, uncovNotReady={uncoveredNotReady}f, uncovMissing={uncoveredMissingFlora}f, uncovBeforeReveal={foliage.UncoveredFramesBeforeReveal}f, visRebuildsUncov={visRebuildsDuringUncov}, ")
                    + FormattableString.Invariant($"minUncov(plants={minUncovPlants}, blades={minUncovBlades}, cover={minUncovCover}, moss={minUncovMoss}), ")
                    + FormattableString.Invariant($"first3PassDelta={passDelta}, settledRemVsCls={settledRemVsClassic}px, firstBright(u{firstBrightUncov})VsCls={firstBrightVsClassic}px, firstBrightVsRem={firstBrightVsRem}px"));

                if (classicNow)
                {
                    if (uncoveredCount == 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: screen never became uncovered after Classic battle return"); }
                    if (returnRevealHoldFrames > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: Classic battle return engaged RevealHold ({returnRevealHoldFrames}f)"); }
                    if (passDelta > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: FloraDrawPass drew in Classic after battle return (delta={passDelta})"); }
                }
                else
                {
                    if (expectKept)
                    {
                        if (!sawParkedInBattle) { ok = false; _report.AppendLine($"  FAIL [{tag}]: field foliage was not parked during battle"); }
                        if (returnNotReadyFrames > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: kept foliage was not Ready on {returnNotReadyFrames} return frame(s)"); }
                        if (returnMissingFloraFrames > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: kept foliage/grass/flora/moss was missing on {returnMissingFloraFrames} return frame(s)"); }
                        if (returnRevealHoldFrames > 0 || foliage.SetupFrames > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: foliage rebuilt/held after parked battle return (holdFrames={returnRevealHoldFrames}, setupFrames={foliage.SetupFrames})"); }
                    }
                    if (uncoveredCount == 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: screen never became uncovered after battle return"); }
                    if (uncoveredNotReady > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: foliage was not Ready on {uncoveredNotReady} uncovered frame(s)"); }
                    if (uncoveredMissingFlora > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: foliage/grass/flora/moss missing on {uncoveredMissingFlora} uncovered frame(s)"); }
                    if (foliage.UncoveredFramesBeforeReveal > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: UncoveredFramesBeforeReveal={foliage.UncoveredFramesBeforeReveal}"); }
                    if (visRebuildsDuringUncov > 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: {visRebuildsDuringUncov} late visibility rebuild(s) after uncover"); }
                    if (preGenerated > 0 && uncoveredCount >= 3 && passDelta <= 0) { ok = false; _report.AppendLine($"  FAIL [{tag}]: FloraDrawPass did not draw on first uncovered frames (delta={passDelta})"); }
                    if (settledRemVsClassic > 2000 && firstBrightVsClassic < 0)
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: no bright uncovered frame was captured after battle return"); }
                    if (settledRemVsClassic > 2000 && firstBrightVsClassic >= 0 && firstBrightVsClassic < settledRemVsClassic / 2)
                    { ok = false; _report.AppendLine($"  FAIL [{tag}]: first bright frame matches Classic too closely ({firstBrightVsClassic}px vs settled {settledRemVsClassic}px)"); }
                }

                // Restore look / normal speed / off auto-battle between modes.
                if (switchedF7InBattle && !LiveLook.Pinned) { LiveLook.Set(false, "after-battle-f7-restore"); for (int i = 0; i < 6; i++) yield return null; }
                host.Game.SetSpeed(1.0);
                if (host.View.Current is { Boosters: { AutoBattle: true } }) { host.Tap(autoBattleKey); for (int i = 0; i < 6; i++) yield return null; }
            }

            verdict(ok);
        }

        private static void CountFoliageResources(out int foliageMeshes, out int foliageMats, out int pathRt, out int tempRt)
        {
            foliageMeshes = 0;
            var meshes = Resources.FindObjectsOfTypeAll<Mesh>();
            for (int i = 0; i < meshes.Length; i++)
                if (meshes[i] != null && meshes[i].name.EndsWith(" (foliage)", StringComparison.Ordinal)) foliageMeshes++;
            foliageMats = 0;
            var mats = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null) continue;
                string n = m.name;
                if (n.EndsWith(" (foliage)", StringComparison.Ordinal) || n.EndsWith(" (moss)", StringComparison.Ordinal)
                    || n.EndsWith(" (path)", StringComparison.Ordinal))
                    foliageMats++;
            }
            CountPathRenderTextures(out _, out pathRt, out tempRt);
        }

        private IEnumerator BattleLeak20Check(GameHost host, FoliageRuntime foliage, string startLevel,
            int bf, int bg, int bn, double speed, Func<bool> late, Action<bool> verdict)
        {
            const int confirmKey = 0x1c;
            const int totalBattles = 20;
            bool ok = true;
            var stall = new SelfTestProgress("FoliageLeak20");
            host.Game!.SetSpeed(speed);

            int baseMeshes = -1, baseMats = -1, basePathRt = -1, baseTmpRt = -1, baseTotRt = -1;
            long baseAlloc = 0;
            for (int b = 1; b <= totalBattles && !late(); b++)
            {
                while (!late() && (!Settled(host) || !foliage.Ready)) yield return null;
                if (late() || StateView3D.Instance?.MapLevel != startLevel)
                { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: did not settle on {startLevel}"); break; }
                if (!host.Game.RequestBattle(bf, bg, bn))
                { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: RequestBattle refused: {host.Game.LastError}"); break; }

                double lim = Time.realtimeSinceStartupAsDouble + 25.0;
                while (!late() && Time.realtimeSinceStartupAsDouble < lim
                    && !(host.View.Current is { World: { Battle: true } } && StateView3D.Instance is { MapLevel: var ml } && ml.StartsWith("/btlmap/", StringComparison.Ordinal)))
                    yield return null;
                if (host.View.Current?.World.Battle != true)
                { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: did not enter battle"); break; }
                yield return null;
                yield return null;
                if (!foliage.ParkedForBattle)
                { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: foliage was not parked during battle"); break; }

                double driveStart = Time.realtimeSinceStartupAsDouble;
                double driveLimit = driveStart + 40.0;
                double winSent = -10.0, nextTap = driveStart + 0.25;
                while (!late() && Time.realtimeSinceStartupAsDouble < driveLimit)
                {
                    var cur = host.View.Current;
                    var world = StateView3D.Instance;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (cur != null && stall.Check(now, $"leak20 #{b}", cur.Update, 15.0, "battle exit"))
                    { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: {stall.Message}"); break; }
                    if (world != null && world.MapLevel == startLevel) break;
                    if (cur != null && cur.World.Battle && cur.Menus.BattleWindow != 0 && !cur.Menus.BattleEnd.Open && now - winSent > 2.5)
                    {
                        host.Game.RequestBattleWin();
                        winSent = now;
                    }
                    else if (cur != null && now >= nextTap && (cur.Menus.BattleEnd.Open || !cur.World.Battle || (now - driveStart > 1.2 && winSent > 0)))
                    {
                        if (SelfTestInput.TapIfIdle(host, confirmKey, 2)) nextTap = now + 0.25;
                    }
                    yield return null;
                }
                if (StateView3D.Instance?.MapLevel != startLevel)
                { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: did not return to {startLevel}"); break; }
                if (!foliage.Ready || foliage.SetupFrames > 0)
                { ok = false; _report.AppendLine($"  FAIL [leak20 #{b}]: rebuilt on return (ready={foliage.Ready}, setupFrames={foliage.SetupFrames})"); break; }

                // Tap through any trailing results/fade briefly until settled.
                double settleLim = Time.realtimeSinceStartupAsDouble + 10.0;
                nextTap = Time.realtimeSinceStartupAsDouble + 0.2;
                while (!late() && Time.realtimeSinceStartupAsDouble < settleLim && !Settled(host))
                {
                    var cur = host.View.Current;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (cur?.Menus.BattleEnd.Open == true && now >= nextTap && SelfTestInput.TapIfIdle(host, confirmKey, 2))
                        nextTap = now + 0.25;
                    yield return null;
                }

                if (b == 1 || b == 5 || b == 10 || b == 15 || b == totalBattles)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    CountFoliageResources(out int meshes, out int mats, out int pathRt, out int tmpRt);
                    CountPathRenderTextures(out int totRt, out _, out _);
                    long natMem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                    long manMem = GC.GetTotalMemory(true);
                    if (b == 1) { baseMeshes = meshes; baseMats = mats; basePathRt = pathRt; baseTmpRt = tmpRt; baseTotRt = totRt; baseAlloc = natMem; }
                    _report.AppendLine(FormattableString.Invariant(
                        $"  [leak20 #{b:00}/{totalBattles}] totalRT={totRt} pathRT={pathRt} tempRT={tmpRt} foliageMeshes={meshes} foliageMats={mats} alloc={natMem / (1024.0 * 1024.0):F1}MB gc={manMem / (1024.0 * 1024.0):F1}MB"));
                    if (meshes != baseMeshes || mats != baseMats || pathRt != basePathRt || tmpRt != baseTmpRt)
                    {
                        ok = false;
                        _report.AppendLine(FormattableString.Invariant(
                            $"  FAIL [leak20 #{b:00}]: foliage resource drift (meshes {baseMeshes}->{meshes}, mats {baseMats}->{mats}, pathRT {basePathRt}->{pathRt}, tempRT {baseTmpRt}->{tmpRt})"));
                    }
                    if (b == totalBattles && totRt > baseTotRt + 2)
                    {
                        ok = false;
                        _report.AppendLine(FormattableString.Invariant($"  FAIL [leak20]: totalRT grew from {baseTotRt} to {totRt}"));
                    }
                    if (b == totalBattles && (natMem - baseAlloc) > 32L * 1024 * 1024)
                    {
                        ok = false;
                        _report.AppendLine(FormattableString.Invariant(
                            $"  FAIL [leak20]: native alloc grew by {(natMem - baseAlloc) / (1024.0 * 1024.0):F1} MB over {totalBattles} battles"));
                    }
                }
            }

            // Verify clean eviction after the 20 battles: enter battle 21, press F7 -> all parked foliage resources drop to 0.
            if (ok && !late() && !LiveLook.Pinned && host.Game.RequestBattle(bf, bg, bn))
            {
                double lim = Time.realtimeSinceStartupAsDouble + 25.0;
                while (!late() && Time.realtimeSinceStartupAsDouble < lim
                    && !(host.View.Current is { World: { Battle: true } } && StateView3D.Instance is { MapLevel: var ml } && ml.StartsWith("/btlmap/", StringComparison.Ordinal)))
                    yield return null;
                yield return null;
                yield return null;
                LiveLook.Set(true, "leak20-evict");
                for (int i = 0; i < 4; i++) yield return null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                CountFoliageResources(out int evMeshes, out int evMats, out int evPathRt, out int evTmpRt);
                long evMem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                _report.AppendLine(FormattableString.Invariant(
                    $"  [leak20 evict] parked={foliage.ParkedForBattle} foliageMeshes={evMeshes} foliageMats={evMats} pathRT={evPathRt} tempRT={evTmpRt} alloc={evMem / (1024.0 * 1024.0):F1}MB"));
                if (foliage.ParkedForBattle || evMeshes != 0 || evMats != 0 || evPathRt != 0 || evTmpRt != 0)
                {
                    ok = false;
                    _report.AppendLine($"  FAIL [leak20 evict]: parked resources not freed on eviction");
                }
                LiveLook.Set(false, "leak20-restore");
            }
            host.Game.SetSpeed(1.0);
            verdict(ok);
        }

        private static Texture2D CaptureRgb24()
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(texture.GetPixels32());
            rgb.Apply();
            Destroy(texture);
            return rgb;
        }

        private IEnumerator MeasureBattleCost(GameHost host, string tag, int seconds)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            ProfilerRecorder gpu = StartRecorder(ProfilerCategory.Render, "GPU Frame Time"),
                main = StartRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time"),
                render = StartRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time"),
                wait = StartRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time"),
                gfxWait = StartRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var mainS = new List<double>();
            var renderS = new List<double>();
            var gpuS = new List<double>();
            var gapS = new List<double>();
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            int n = -30;
            while (Time.realtimeSinceStartupAsDouble < until && host.View.Current?.World.Battle == true)
            {
                yield return null;
                if (++n <= 0) continue;
                double m = main.Valid && main.Count > 0 ? main.LastValue * 1e-6 : 0;
                double w = wait.Valid && wait.Count > 0 ? wait.LastValue * 1e-6 : 0;
                double gw = gfxWait.Valid && gfxWait.Count > 0 ? gfxWait.LastValue * 1e-6 : 0;
                double r = render.Valid && render.Count > 0 ? render.LastValue * 1e-6 : 0;
                double g = gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0 ? gpu.LastValue * 1e-6 : 0;
                if (m > 0) mainS.Add(Math.Max(0, m - Math.Max(w, gw)));
                if (r > 0) renderS.Add(r);
                if (g > 0) gpuS.Add(g);
                gapS.Add(Time.unscaledDeltaTime * 1000.0);
            }
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();
            if (wait.Valid) wait.Dispose();
            if (gfxWait.Valid) gfxWait.Dispose();
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            mainS.Sort(); renderS.Sort(); gpuS.Sort(); gapS.Sort();
            long natMem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            long manMem = GC.GetTotalMemory(false);
            CountPathRenderTextures(out int totRt, out int pathRt, out int tmpRt);
            _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  [{0}] battle-cost ({1}s, {2}x{3}, n={4}): main-work {5:F3} ms (p95 {6:F3}, p99 {7:F3}), render {8:F3} ms (p95 {9:F3}, p99 {10:F3}), GPU {11:F3} ms (p95 {12:F3}, p99 {13:F3}), gap {14:F2} ms (p95 {15:F2}), alloc={16:F1}MB, gc={17:F1}MB, RTs={18} (path={19})",
                tag, seconds, Screen.width, Screen.height, gapS.Count,
                Mean(mainS), Percentile(mainS, .95), Percentile(mainS, .99),
                Mean(renderS), Percentile(renderS, .95), Percentile(renderS, .99),
                Mean(gpuS), Percentile(gpuS, .95), Percentile(gpuS, .99),
                Mean(gapS), Percentile(gapS, .95),
                natMem / (1024.0 * 1024.0), manMem / (1024.0 * 1024.0), totRt, pathRt));
        }

        private void Finish(bool pass, string why)
        {
            string report = _report.ToString();
            File.WriteAllText(Path.Combine(_dir, "report.txt"), report + $"{(pass ? "PASS" : "FAIL")}: {why}\n");
            Debug.Log($"ffx foliage check:\n{report}");
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (foliage: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
