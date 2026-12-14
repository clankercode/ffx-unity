// FFXU (lane R13, rooms-3d): the rebuilt 2D rooms checked on the real game: rebuilt vs flat per room, look pictures, cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.AmbientOcclusion;

namespace FFXU.Runtime.Rooms3D
{
    /// <summary>
    /// <c>--selftest-rooms-3d</c> (lane R13). From developer save <c>--devsave=N</c> (default 7) it warps to each map of
    /// <c>--rooms-3d-maps=263,152,...</c> and, with the game held:
    /// <list type="bullet">
    /// <item>takes the room from the game's camera rebuilt and flat (<see cref="RebuiltRoom.ForceFlat"/>) in the same
    /// frame, with shadows and SSAO off, and writes the difference (mean and max per channel, the share of pixels off by
    /// more than 8 and 32, and where those lie) to <c>DIR/rooms.tsv</c>; pictures (<c>--rooms-3d-pictures</c>) go to
    /// <c>DIR/MAP-KEY-{rebuilt,flat}.jpg</c> and an 8x difference <c>-diff8.png</c>;</item>
    /// <item>for <c>--rooms-3d-look=263,152</c>: rebuilt and flat again with Shadows High and SSAO on;</item>
    /// <item>logs the build: main-thread time in all, the longest frame's share and the frames it took, and the load:
    /// the longest frame's main-thread work from the warp until the room is drawn;</item>
    /// <item><c>--rooms-3d-cost=S</c> (<c>--rooms-3d-cost-map=263</c>): uncapped frame work rebuilt, flat, rebuilt
    /// (main work minus waits, render thread, GPU; mean/p95/p99).</item>
    /// </list>
    /// Fails if no room was rebuilt, if a rebuilt room that should draw does not, or (<c>--rooms-3d-max-mean=F</c>) if
    /// a room's mean difference is above F. With <c>--no-rooms-3d</c> it only logs the loads (the before run).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class Rooms3DSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 30;
        private string _dir = "";
        private string _where = "starting";
        private double _progress;
        private bool _finish;
        private readonly List<string> _rows = new List<string>();
        private readonly List<string> _failures = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-rooms-3d"))
                new GameObject("FFXU rooms-3d self-test").AddComponent<Rooms3DSelfTest>();
        }

        private void Start()
        {
            string dir = GameSettings.Arg("rooms-3d-out") ?? "rooms-3d";
            _dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
            Directory.CreateDirectory(_dir);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy()
        {
            RebuiltRoom.ForceFlat = false;
            GameHost.Instance?.HoldPause(this, false);
        }

        private static void Log(string line) => Debug.Log("ffx rooms-3d test: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 120;
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds) { Finish(false, $"stuck {StallSeconds:F0} s at: {_where}"); yield break; }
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

        private static bool TryParseWalk(string? text, out Vector3 goal)
        {
            goal = Vector3.zero;
            if (string.IsNullOrEmpty(text)) return false;
            var parts = text!.Split(',');
            if (parts.Length != 2
                || !float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                return false;
            goal = new Vector3(x, 0, z);
            return true;
        }

        private IEnumerator WalkTo(Vector3 goal)
        {
            Key[] arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
            bool[] down = new bool[4];
            void SetArrow(int i, bool on)
            {
                if (down[i] == on) return;
                down[i] = on;
                if (ScanCode.Of(arrows[i]) is int scan) Host.Game?.ScanInput(scan, on);
            }
            void ReleaseAll() { for (int i = 0; i < 4; i++) SetArrow(i, false); }

            Host.Capture(this, true);
            float side = 1f, best = float.MaxValue;
            double deadline = Time.realtimeSinceStartupAsDouble + 12.0, progressed = Time.realtimeSinceStartupAsDouble;
            bool flipped = false;
            try
            {
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    Progress("walk");
                    var s = Host.View.Current;
                    var cam = StateView3D.ClassicCamera;
                    if (s == null || cam == null || !s.World.PlayerControl || s.World.MapChange) { ReleaseAll(); break; }
                    Vector3 pos = Vector3.zero;
                    bool found = false;
                    foreach (var a in s.Actors)
                        if (a.Kind == 0 && a.Id == 1) { pos = GameStateView.FieldPoint(a.Position); found = true; break; }
                    if (!found) { ReleaseAll(); break; }
                    var delta = new Vector3(goal.x - pos.x, 0, goal.z - pos.z);
                    float dist = delta.magnitude;
                    if (dist < 14f) break;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (dist < best - 1f) { best = dist; progressed = now; }
                    else if (!flipped && now - progressed > 2.0) { flipped = true; side = -side; best = float.MaxValue; progressed = now; }
                    else if (now - progressed > 4.0) break;
                    var dir = delta / dist;
                    var fwd = new Vector3(cam.transform.forward.x, 0, cam.transform.forward.z).normalized;
                    var rgt = new Vector3(cam.transform.right.x, 0, cam.transform.right.z).normalized;
                    float ahead = Vector3.Dot(dir, fwd), across = Vector3.Dot(dir, rgt) * side;
                    SetArrow(0, ahead > .38f); SetArrow(1, ahead < -.38f);
                    SetArrow(2, across < -.38f); SetArrow(3, across > .38f);
                    yield return null;
                }
            }
            finally
            {
                ReleaseAll();
                Host.Capture(this, false);
            }
            yield return Frames(20, "walk-settle");
        }

        private IEnumerator Run()
        {
            double bootEnd = Time.realtimeSinceStartupAsDouble + 120;
            while (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null)
            {
                if (Time.realtimeSinceStartupAsDouble > bootEnd) { Finish(false, "the game did not start"); yield break; }
                Progress("boot");
                yield return null;
            }
            var game = Host.Game!;
            int save = GameSettings.Int("devsave", 7);
            yield return Settle(20, false, "developer save");
            int devsaveMap = Host.View.Current?.World.Map ?? -1;
            var maps = Ints(GameSettings.Arg("rooms-3d-maps"));
            var look = new HashSet<int>(Ints(GameSettings.Arg("rooms-3d-look")));
            bool hasWalk = TryParseWalk(GameSettings.Arg("rooms-3d-walk"), out var walkGoal);
            bool pictures = GameSettings.Flag("rooms-3d-pictures");
            int costSeconds = GameSettings.Int("rooms-3d-cost", 0);
            int costMap = GameSettings.Int("rooms-3d-cost-map", maps.Count > 0 ? maps[0] : 0);
            float maxMean = GameSettings.Arg("rooms-3d-max-mean") is { } mm && float.TryParse(mm, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : -1;
            _rows.Add("map\tkey\tlevel\trebuilt\tdrawing\twhy\tscene\tplanes\tcam_dist\tcam_deg\tfov_deg\tbuild_ms\tbuild_step_max_ms\tbuild_frames\t" +
                      "load_max_main_ms\tload_frames\tmean\tmax\tshare8\tshare32\tbox32");
            int rebuilt = 0;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            double MainWork()
            {
                if (!recMain.Valid || recMain.LastValue <= 0) return 0;
                double wp = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0;
                double wf = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0;
                return Math.Max(0, recMain.LastValue * 1e-6 - wp - wf);
            }

            bool costRan = false;
            for (int mi = 0; mi < maps.Count; mi++)
            {
                int map = maps[mi];
                // from the developer save before each subsequent map (the first map already settled on --devsave)
                if (mi > 0 && Host.View.Current?.World.Map != devsaveMap)
                {
                    if (!game.RequestDevSave(save)) { _failures.Add($"devsave {save}: {game.LastError}"); continue; }
                    yield return Settle(20, false, $"devsave before {map}", devsaveMap);
                }
                Progress($"warp {map}");
                if (Host.View.Current?.World.Map != map && !game.RequestMapJump(map, 0))
                { Log($"map {map}: warp refused ({game.LastError})"); _rows.Add($"{map}\t-\t-\trefused"); continue; }
                double loadMax = 0;
                int loadFrames = 0;
                double end = Time.realtimeSinceStartupAsDouble + 25;
                bool arrived = false;
                // the load: every frame from the request until the room is shown and its rebuild draws (or settles)
                double drawnSince = -1;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    loadFrames++;
                    loadMax = Math.Max(loadMax, MainWork());
                    Progress($"loading {map}");
                    var s = Host.View.Current;
                    var w = StateView3D.Instance;
                    if (s == null || w == null) continue;
                    bool here = WarpWait.IsReady(Host, map) && !s.World.SceneLoading && w.ModelsPending == 0;
                    if (!here) { drawnSince = -1; continue; }
                    arrived = true;
                    var r = w.RebuiltRoom;
                    bool done = RebuiltRoom.ForceFlat || MapLayers.RebuildOff || r == null || r.Drawing
                        || (r.Built && Time.realtimeSinceStartupAsDouble > end - 17);
                    if (!done) { drawnSince = -1; continue; }
                    if (drawnSince < 0) drawnSince = Time.realtimeSinceStartupAsDouble;
                    if (Time.realtimeSinceStartupAsDouble - drawnSince > .6) break;
                }
                var snap = Host.View.Current;
                var world = StateView3D.Instance!;
                string level = snap?.World.Level ?? "";
                string key = ShadowRule.Key(level);
                if (!arrived) { Log($"map {map}: never arrived (at {level})"); _rows.Add($"{map}\t{key}\t{level}\tnot-arrived"); continue; }
                if (mi == 0 && hasWalk) yield return WalkTo(walkGoal);
                var room = world.RebuiltRoom;
                string head = string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}\t{8:F4}\t{9:F4}\t{10:F4}\t{11:F2}\t{12:F2}\t{13}\t{14:F2}\t{15}",
                    map, key, level, room != null ? 1 : 0, room?.Drawing == true ? 1 : 0, room == null ? "none" : room.Drawing ? "" : room.Why,
                    room?.Scene ?? -1, room?.PlaneCount ?? 0, room?.LastDifference.Distance ?? -1, room?.LastDifference.Angle ?? -1,
                    room?.LastDifference.Fov ?? -1, room?.BuildMs ?? 0, room?.BuildStepMaxMs ?? 0, room?.BuildFrames ?? 0, loadMax, loadFrames);
                Log($"room {key} (map {map}): rebuilt={room != null} drawing={room?.Drawing} why='{room?.Why}' scene={room?.Scene} planes={room?.PlaneCount} " +
                    $"cam=({room?.LastDifference.Distance:F4},{room?.LastDifference.Angle:F4},{room?.LastDifference.Fov:F4}) build={room?.BuildMs:F2} ms in {room?.BuildFrames} frames " +
                    $"(longest {room?.BuildStepMaxMs:F2} ms) load longest frame {loadMax:F2} ms over {loadFrames} frames");
                if (room == null || !room.Drawing) { _rows.Add(head + "\t-\t-\t-\t-\t-"); continue; }
                rebuilt++;

                Host.HoldPause(this, true);
                yield return Frames(4, $"hold {key}");
                // the plain comparison: the picture alone (no real-time shadows, no SSAO), rebuilt then flat
                OptionsPanelShadows(ShadowLevel.Off);
                AmbientOcclusionRuntime.SetOverride(false);
                Texture2D? a = null, b = null;
                yield return Frames(3, $"plain {key}");
                yield return Capture(t => a = t);
                RebuiltRoom.ForceFlat = true;
                yield return Frames(3, $"flat {key}");
                yield return Capture(t => b = t);
                RebuiltRoom.ForceFlat = false;
                string stem = mi == 0 && hasWalk ? $"{map:000}-s{room.Scene}-{key}" : $"{map:000}-{key}";
                var d = Compare(a!, b!, pictures ? Path.Combine(_dir, $"{stem}-diff8.png") : null);
                if (pictures) { Save(a!, $"{stem}-rebuilt.jpg"); Save(b!, $"{stem}-flat.jpg"); }
                Destroy(a); Destroy(b);
                _rows.Add(head + string.Format(CultureInfo.InvariantCulture, "\t{0:F4}\t{1}\t{2:F5}\t{3:F5}\t{4}", d.Mean, d.Max, d.Share8, d.Share32, d.Box));
                Log(string.Format(CultureInfo.InvariantCulture, "diff {0} (map {1}): mean={2:F4} max={3} share8={4:F5} share32={5:F5} box32={6}",
                    key, map, d.Mean, d.Max, d.Share8, d.Share32, d.Box));
                if (maxMean >= 0 && d.Mean > maxMean) _failures.Add($"{key}: mean difference {d.Mean:F3} > {maxMean}");

                if (look.Contains(map))
                {
                    OptionsPanelShadows(ShadowLevel.High);
                    AmbientOcclusionRuntime.SetOverride(true);
                    // the shadow map and SSAO settle over a few frames
                    yield return Frames(8, $"look {key}");
                    yield return Capture(t => a = t);
                    RebuiltRoom.ForceFlat = true;
                    yield return Frames(8, $"look flat {key}");
                    yield return Capture(t => b = t);
                    RebuiltRoom.ForceFlat = false;
                    var dl = Compare(a!, b!, Path.Combine(_dir, $"{stem}-look-diff8.png"));
                    Save(a!, $"{stem}-look-rebuilt.jpg"); Save(b!, $"{stem}-look-flat.jpg");
                    Destroy(a); Destroy(b);
                    Log(string.Format(CultureInfo.InvariantCulture, "look {0}: rebuilt vs flat with shadows High + SSAO: mean={1:F4} max={2} share8={3:F5} box8={4}",
                        key, dl.Mean, dl.Max, dl.Share8, dl.Box8));
                }
                AmbientOcclusionRuntime.SetOverride(null);
                OptionsPanelShadows(null);
                Host.HoldPause(this, false);
                if (costSeconds > 0 && map == costMap && !costRan) { costRan = true; yield return MeasureCost(costSeconds, key); }
            }
            if (maps.Count > 0 && costSeconds > 0 && !costRan) Log($"cost map {costMap} not in the list: no cost run");
            File.WriteAllLines(Path.Combine(_dir, "rooms.tsv"), _rows);
            if (rebuilt == 0 && !MapLayers.RebuildOff) _failures.Add("no room was rebuilt");
            Finish(_failures.Count == 0, _failures.Count == 0 ? $"{rebuilt} rooms rebuilt and compared ({maps.Count} asked)" : string.Join("; ", _failures));
        }

        private static void OptionsPanelShadows(ShadowLevel? level) =>
            UI.OptionsPanel.ApplyShadowsForRun(level.HasValue ? (int)level.Value : UserSettings.Effective().Shadows);

        private IEnumerator Settle(double seconds, bool needRebuild, string where, int expectedMap = -1)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds, since = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress(where);
                var s = Host.View.Current;
                var w = StateView3D.Instance;
                bool ok = s != null && w != null && !s.World.MapChange && !s.World.SceneLoading
                          && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                          && !s.World.Level.StartsWith("/map/titl/", StringComparison.Ordinal)
                          && (expectedMap < 0 || s.World.Map == expectedMap)
                          && w.MapLevel == s.World.Level && w.ModelsPending == 0 && (!needRebuild || w.RoomRebuilt);
                if (ok) { if (since < 0) since = Time.realtimeSinceStartupAsDouble; if (Time.realtimeSinceStartupAsDouble - since > 1) yield break; }
                else since = -1;
                yield return null;
            }
        }

        private static IEnumerator Capture(Action<Texture2D> done)
        {
            yield return new WaitForEndOfFrame();
            var raw = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(raw.width, raw.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(raw.GetPixels32());
            rgb.Apply(false, false);
            Destroy(raw);
            done(rgb);
        }

        private void Save(Texture2D t, string name) => File.WriteAllBytes(Path.Combine(_dir, name), t.EncodeToJPG(88));

        internal readonly struct Diff
        {
            public readonly double Mean, Share8, Share32;
            public readonly int Max;
            public readonly string Box, Box8;
            public Diff(double mean, int max, double share8, double share32, string box, string box8)
            { Mean = mean; Max = max; Share8 = share8; Share32 = share32; Box = box; Box8 = box8; }
        }

        /// <summary>
        /// Mean (over pixels and channels) and max channel difference, the share of pixels off by more than 8 and 32,
        /// and the box (x0,y0-x1,y1, image rows from the bottom) holding the pixels off by more than 32 (and 8).
        /// </summary>
        internal static Diff Compare(Texture2D a, Texture2D b, string? diffPng)
        {
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            int w = a.width, n = Math.Min(pa.Length, pb.Length);
            double sum = 0;
            int max = 0, over8 = 0, over32 = 0;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, u0 = int.MaxValue, v0 = int.MaxValue, u1 = -1, v1 = -1;
            Color32[]? img = diffPng != null ? new Color32[n] : null;
            for (int i = 0; i < n; i++)
            {
                int dr = Math.Abs(pa[i].r - pb[i].r), dg = Math.Abs(pa[i].g - pb[i].g), db = Math.Abs(pa[i].b - pb[i].b);
                int m = Math.Max(dr, Math.Max(dg, db));
                sum += (dr + dg + db) / 3.0;
                if (m > max) max = m;
                int x = i % w, y = i / w;
                if (m > 8)
                {
                    over8++;
                    u0 = Math.Min(u0, x); v0 = Math.Min(v0, y); u1 = Math.Max(u1, x); v1 = Math.Max(v1, y);
                }
                if (m > 32)
                {
                    over32++;
                    x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
                }
                if (img != null) img[i] = new Color32((byte)Math.Min(255, dr * 8), (byte)Math.Min(255, dg * 8), (byte)Math.Min(255, db * 8), 255);
            }
            if (img != null)
            {
                var t = new Texture2D(w, n / w, TextureFormat.RGBA32, false);
                t.SetPixels32(img);
                t.Apply(false, false);
                File.WriteAllBytes(diffPng!, t.EncodeToPNG());
                Destroy(t);
            }
            string box = x1 < 0 ? "-" : $"{x0},{y0}-{x1},{y1}";
            string box8 = u1 < 0 ? "-" : $"{u0},{v0}-{u1},{v1}";
            return new Diff(n > 0 ? sum / n : 0, max, n > 0 ? over8 / (double)n : 0, n > 0 ? over32 / (double)n : 0, box, box8);
        }

        // ---- cost: rebuilt, flat, rebuilt (main work minus waits, render thread, GPU: mean/p95/p99) ---------------------

        private IEnumerator MeasureCost(int seconds, string key)
        {
            Application.targetFrameRate = -1;
            Host.HoldPause(this, true);
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var lines = new List<string>();
            foreach (bool flat in new[] { false, true, false, true })
            {
                RebuiltRoom.ForceFlat = flat;
                string label = flat ? "flat" : "rebuilt";
                yield return Frames(30, $"cost {key} {label}: warm");
                var main = new List<double>(8192);
                var render = new List<double>(8192);
                var gpu = new List<double>(8192);
                var gap = new List<double>(8192);
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    Progress($"cost {key} {label}");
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
                var drawing = StateView3D.Instance?.RoomRebuilt == true;
                string line = string.Format(CultureInfo.InvariantCulture,
                    "cost room={0} {1} drawing={2} frames={3} {4}x{5} main_work={6} render={7} gpu={8} gap={9}",
                    key, label, drawing ? 1 : 0, gap.Count, Screen.width, Screen.height, Stats(main), Stats(render), Stats(gpu), Stats(gap));
                lines.Add(line);
                Log(line);
            }
            RebuiltRoom.ForceFlat = false;
            Host.HoldPause(this, false);
            Application.targetFrameRate = 60;
            File.WriteAllLines(Path.Combine(_dir, $"cost-{key}.txt"), lines);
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

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            RebuiltRoom.ForceFlat = false;
            GameHost.Instance?.HoldPause(this, false);
            if (_rows.Count > 0) File.WriteAllLines(Path.Combine(_dir, "rooms.tsv"), _rows);
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-rooms-3d: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.2f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
