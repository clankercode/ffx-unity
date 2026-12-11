// FFXU (lane B64, room-graph): automated player self-test (--selftest-room-graph).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-room-graph --devsave=7 --assume-focus [--room-graph-shots=DIR] [--graph-keys] [--graph-pad]</c>.
    /// <para>Default: opens the debug launcher with <c>~</c>, chooses "Room graph", waits for off-thread data + layout,
    /// verifies room/edge/region counts, current room marking, disk cache, search, and open pan cost, saves pictures
    /// (whole graph, Besaid zoomed, hover+details card), and closes with Esc.</para>
    /// <para>With <c>--graph-keys</c>: exercises keyboard-only selection (arrows to a known neighbour), zoom, opening the
    /// card (Enter), walking rows to Warp, checking Warp offered or refused with reason, and closing with Esc twice.</para>
    /// <para>With <c>--graph-pad</c>: exercises the same path plus right-stick pan, trigger zoom, Fit (West), and Current
    /// (RB) using a virtual <see cref="Gamepad"/>, verifying pad hint glyphs.</para>
    /// </summary>
    [DefaultExecutionOrder(1110)]
    internal sealed class RoomGraphSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private const double LoadLimit = 25.0;

        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-room-graph"))
                new GameObject("Room graph self-test").AddComponent<RoomGraphSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy() => _input.Dispose();

        private static void Say(string what) => Debug.Log($"ffx selftest room-graph: {what}");

        private void Press(params Key[] keys) => _input.Press(keys);

        private IEnumerator Tap(Key key) => _input.Tap(key);

        private void SendPad(GamepadState state) => _input.SendPad(state);

        private IEnumerator TapPad(GamepadButton button) => _input.TapPad(button);

        private void RemoveVirtualPad() => _input.RemovePad();

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && Ui.Instance is { Pause: { Warm: true } };

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            // Allow UI Toolkit layout, Painter2D redraw, and render pipeline to settle cleanly.
            for (int i = 0; i < 8; i++) yield return null;
            // The hidden display's read-back sometimes returns an all-black frame (review B64: 2 of 5 local-box runs,
            // game picture included): take it again a few frames later before calling the picture blank.
            Texture2D rgba = null!;
            Color32[] px = Array.Empty<Color32>();
            double meanLuma = 0.0;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                {
                    Destroy(rgba);
                    for (int i = 0; i < 10; i++) yield return null;
                }
                yield return new WaitForEndOfFrame();
                rgba = ScreenCapture.CaptureScreenshotAsTexture();
                px = rgba.GetPixels32();
                long sum = 0;
                int step = Math.Max(1, px.Length / 4096);
                int sampled = 0;
                for (int i = 0; i < px.Length; i += step)
                {
                    sum += px[i].r + px[i].g + px[i].b;
                    sampled++;
                }
                meanLuma = sampled > 0 ? (double)sum / (sampled * 3.0) : 0.0;
                if (meanLuma >= 5.0) break;
                Say($"picture {name} read back blank (attempt {attempt + 1}); taking it again");
            }
            int w = rgba.width, h = rgba.height;
            var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
            rgb.SetPixels32(px);
            rgb.Apply();
            string file = Path.Combine(dir, name);
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(rgba);
            Say($"picture {file} ({w}x{h}, meanLuma={meanLuma:F1})");
            if (meanLuma < 5.0) Finish(false, $"captured picture {name} appears blank (meanLuma={meanLuma:F1})");
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (Ready()) { if (readySince < 0) readySince = now; } else readySince = -1;
                if (readySince >= 0 && now - readySince > 1.2) break;
                yield return null;
            }

            var host = GameHost.Instance!;
            int currentMap = host.View.Current!.World.Map;
            string? shots = GameSettings.Arg("room-graph-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d))
                : null;

            if (DebugLauncher.Instance is not { } launcher) { Finish(false, "DebugLauncher is not installed (not a dev build?)"); yield break; }
            if (RoomGraphView.Instance is not { } graph) { Finish(false, "RoomGraphView is not installed"); yield break; }

            // 1. Open debug launcher via ~ and choose Room graph.
            Say($"in field (map {currentMap}, {Screen.width}x{Screen.height}); opening launcher");
            yield return Tap(Key.Backquote);
            double began = Time.realtimeSinceStartupAsDouble;
            while (!launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "~ did not open debug launcher"); yield break; }
                yield return null;
            }
            if (LauncherEntries.Find("room-graph") == null) { Finish(false, "launcher has no 'room-graph' entry"); yield break; }
            if (!launcher.Choose("room-graph")) { Finish(false, "could not choose 'room-graph' entry"); yield break; }

            began = Time.realtimeSinceStartupAsDouble;
            while (!graph.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Room graph did not open"); yield break; }
                yield return null;
            }
            if (!host.Captured) { Finish(false, "Room graph is open but did not capture game input"); yield break; }

            // 2. Wait for off-thread load & layout.
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsLoading || graph.Model == null || graph.Layout == null)
            {
                if (!string.IsNullOrEmpty(graph.LoadError)) { Finish(false, $"load error: {graph.LoadError}"); yield break; }
                if (Time.realtimeSinceStartupAsDouble - began > LoadLimit) { Finish(false, "room graph load timed out"); yield break; }
                yield return null;
            }

            var model = graph.Model!;
            var layout = graph.Layout!;
            Say($"loaded {model.Rooms.Count} rooms, {model.Edges.Count} edges, {layout.Regions.Count} regions (cache={graph.LoadedFromCache}, {graph.LoadElapsedMs:F1} ms)");

            if (model.Rooms.Count < 250) { Finish(false, $"unexpectedly low room count: {model.Rooms.Count}"); yield break; }
            if (model.Edges.Count < 200) { Finish(false, $"unexpectedly low edge count: {model.Edges.Count}"); yield break; }
            if (layout.Regions.Count < 18) { Finish(false, $"unexpectedly low region count: {layout.Regions.Count}"); yield break; }
            if (graph.CurrentMap != currentMap) { Finish(false, $"current map mismatch: graph={graph.CurrentMap}, world={currentMap}"); yield break; }
            if (!model.RoomsByMap.ContainsKey(currentMap)) { Finish(false, $"current map {currentMap} missing from room graph"); yield break; }
            if (!layout.Positions.ContainsKey(currentMap)) { Finish(false, $"current map {currentMap} has no layout position"); yield break; }

            // Check on-disk cache.
            string cachePath = RoomGraphData.CachePath(Paths.Data);
            if (!File.Exists(cachePath)) { Finish(false, $"cache file was not written at {cachePath}"); yield break; }
            string lang = MessageView.LanguageCode(host.View.Current!.World.Language);
            string expectedKey = RoomGraphData.ComputeCacheKey(host.GameDirectory ?? Paths.Game, lang);
            var roundTrip = RoomGraphData.TryLoadCache(cachePath, expectedKey);
            if (roundTrip == null || roundTrip.Rooms.Count != model.Rooms.Count)
            { Finish(false, "on-disk cache failed validation round trip"); yield break; }
            Say($"ok   cache validated ({new FileInfo(cachePath).Length} bytes, key={expectedKey})");

            // Check search.
            var searchRes = RoomGraphView.SearchRooms(model, currentMap.ToString());
            if (searchRes.Count == 0 || searchRes[0].Map != currentMap)
            { Finish(false, $"search by current map {currentMap} failed"); yield break; }

            if (GameSettings.Flag("room-graph-cost"))
            {
                yield return RunCost(host, graph, currentMap, GameSettings.Int("room-graph-cost-seconds", 3));
                yield break;
            }

            if (GameSettings.Flag("graph-pad") || GameSettings.Flag("graph-keys"))
                Say(ArrowReachability(layout, currentMap));
            if (GameSettings.Flag("graph-pad"))
            {
                yield return RunPadPath(host, graph, currentMap, shots);
                yield break;
            }
            if (GameSettings.Flag("graph-keys"))
            {
                yield return RunKeysPath(host, graph, currentMap, shots);
                yield break;
            }

            // 3. Verify 3D is default, capture 3D Spira / Besaid region / Room+card pictures, then switch via Tab to 2D.
            if (!graph.Is3DMode || graph.Layout3D == null)
            { Finish(false, $"expected 3D view as default on open (is3D={graph.Is3DMode}, layout3D={graph.Layout3D != null})"); yield break; }

            graph.FitAll(immediate: true);
            yield return null;
            if (graph.ZoomLevel3D != RoomGraphZoomLevel.Spira)
            { Finish(false, $"FitAll should frame Spira zoom level, got {graph.ZoomLevel3D} (dist={graph.OrbitCamera.Distance:F1})"); yield break; }
            yield return Shot(shots, "room-graph-3d-spira.png");
            if (_finished) yield break;

            graph.FocusRegion("besaid", immediate: true);
            yield return null;
            if (graph.ZoomLevel3D != RoomGraphZoomLevel.Region)
            { Finish(false, $"FocusRegion(besaid) should frame Region zoom level, got {graph.ZoomLevel3D} (dist={graph.OrbitCamera.Distance:F1})"); yield break; }
            yield return Shot(shots, "room-graph-3d-besaid.png");
            if (_finished) yield break;

            graph.CenterOnRoom(currentMap, 1.45f, immediate: true);
            graph.SelectRoom(currentMap);
            yield return null;
            if (!graph.DetailsCardVisible)
            { Finish(false, "expected details card visible for current room in 3D view"); yield break; }
            if (graph.ZoomLevel3D != RoomGraphZoomLevel.Room)
            { Finish(false, $"CenterOnRoom should frame Room zoom level, got {graph.ZoomLevel3D} (dist={graph.OrbitCamera.Distance:F1})"); yield break; }
            yield return Shot(shots, "room-graph-3d-room-card.png");
            if (_finished) yield break;

            // Switch to 2D via Tab: selection and open details card must stay intact.
            yield return Tap(Key.Tab);
            if (graph.Is3DMode)
            { Finish(false, "Tab did not switch from 3D view to 2D view"); yield break; }
            if (graph.SelectedMap != currentMap || !graph.DetailsCardVisible)
            { Finish(false, $"switching to 2D lost selection/card (selected={graph.SelectedMap}, card={graph.DetailsCardVisible})"); yield break; }
            yield return Shot(shots, "room-graph-2d-switched.png");
            if (_finished) yield break;

            // Switch back to 3D via Tab and verify selection stays intact.
            yield return Tap(Key.Tab);
            if (!graph.Is3DMode || graph.SelectedMap != currentMap || !graph.DetailsCardVisible)
            { Finish(false, $"Tab back to 3D failed (is3D={graph.Is3DMode}, selected={graph.SelectedMap}, card={graph.DetailsCardVisible})"); yield break; }
            Say($"ok   3D zoom levels (Spira/Region/Room) + Tab 3D<->2D switch verified; story={graph.LiveState.StoryProgress}, visited={graph.LiveState.SaveVisited.Count}, openMs={graph.LastOpenMs:F1}");

            // 4. Close with Esc twice (unpin card, then close graph) and verify input released.
            yield return Tap(Key.Escape);
            yield return Tap(Key.Escape);
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsOpen || RoomGraphView.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Esc did not close Room graph / release input"); yield break; }
                yield return null;
            }
            if (host.Captured) { Finish(false, "game input remained captured after closing Room graph"); yield break; }

            Finish(true, $"{Screen.width}x{Screen.height}: 3D default + Spira/Region/Room + Tab 2D switch, {model.Rooms.Count} rooms, {model.Edges.Count} edges, {layout.Regions.Count} regions, current map {currentMap} marked, story={graph.LiveState.StoryProgress}, cache valid, Esc closed");
        }

        private IEnumerator RunCost(GameHost host, RoomGraphView graph, int currentMap, int seconds)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            // Record cold open time from the already-opened graph, then close for closed baseline.
            double coldOpenMs = graph.LastOpenMs;
            bool coldFromCache = graph.LoadedFromCache;
            Say($"cost cold_open={coldOpenMs:F2}ms (fromCache={coldFromCache}, loadElapsed={graph.LoadElapsedMs:F2}ms, mainThreadLand={graph.LastLandMs:F2}ms)");

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            IEnumerator MeasurePhase(string name, Action? perFrame)
            {
                // 0.8 s warmup
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 0.8;)
                {
                    perFrame?.Invoke();
                    yield return null;
                }
                var mainWork = new List<double>(1024);
                var renderMs = new List<double>(1024);
                var gpuMs = new List<double>(1024);
                var frameGap = new List<double>(1024);
                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    perFrame?.Invoke();
                    yield return null;
                    frameGap.Add(Time.unscaledDeltaTime * 1000.0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double main = recMain.LastValue * 1e-6;
                        double waitP = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double waitF = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainWork.Add(Math.Max(0.0, main - waitP - waitF));
                    }
                    if (recRender.Valid && recRender.LastValue > 0) renderMs.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpuMs.Add(recGpu.LastValue * 1e-6);
                }
                double gapMean = Mean(frameGap);
                double fps = gapMean > 0.01 ? 1000.0 / gapMean : 0.0;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms p99={6:F3}ms | " +
                    "render mean={7:F3}ms p95={8:F3}ms p99={9:F3}ms | gpu mean={10:F3}ms p95={11:F3}ms p99={12:F3}ms | " +
                    "frame_gap mean={13:F3}ms p95={14:F3}ms p99={15:F3}ms ({16:F1} fps)",
                    name, frameGap.Count, Screen.width, Screen.height,
                    Mean(mainWork), Pct(mainWork, 0.95), Pct(mainWork, 0.99),
                    Mean(renderMs), Pct(renderMs, 0.95), Pct(renderMs, 0.99),
                    Mean(gpuMs), Pct(gpuMs, 0.95), Pct(gpuMs, 0.99),
                    gapMean, Pct(frameGap, 0.95), Pct(frameGap, 0.99), fps));
            }

            // 1. Closed baseline.
            graph.Close();
            yield return MeasurePhase("closed_baseline", null);

            // 2. Warm reopen time.
            graph.Show(host);
            yield return null;
            double warmOpenMs = graph.LastOpenMs;
            Say($"cost warm_open={warmOpenMs:F2}ms");

            // 3. 3D All of Spira (gently orbiting).
            graph.SetViewMode(true, immediate: true);
            graph.FitAll(immediate: true);
            yield return MeasurePhase("open_3d_spira", () => graph.OrbitCamera.OrbitBy(12f * Time.unscaledDeltaTime, 0f));

            // 4. 3D Besaid Region (gently orbiting).
            graph.FocusRegion("besaid", immediate: true);
            yield return MeasurePhase("open_3d_region", () => graph.OrbitCamera.OrbitBy(12f * Time.unscaledDeltaTime, 0f));

            // 5. 3D Current room & neighbours with details card open.
            graph.CenterOnRoom(currentMap, 1.45f, immediate: true);
            graph.SelectRoom(currentMap);
            yield return MeasurePhase("open_3d_room", () => graph.OrbitCamera.OrbitBy(12f * Time.unscaledDeltaTime, 0f));

            // 6. 2D view after switching.
            graph.SetViewMode(false, immediate: true);
            yield return MeasurePhase("open_2d_switched", null);

            graph.Close();
            Finish(true, $"cost complete: cold={coldOpenMs:F1}ms warm={warmOpenMs:F2}ms ({Screen.width}x{Screen.height})");
        }

        private static (Vector2 Dir, Key ArrowKey, GamepadButton DpadButton, int TargetMap) FindAnyDirectionalNeighbor(
            RoomGraphView graph,
            int fromMap)
        {
            IReadOnlyDictionary<int, Vector2> positions;
            if (graph.Is3DMode && graph.Layout3D != null)
            {
                var proj = new Dictionary<int, Vector2>(graph.Layout3D.Positions.Count);
                Vector2 viewSize = new Vector2(Screen.width, Math.Max(Screen.height - 46f, 100f));
                foreach (var kv in graph.Layout3D.Positions)
                    if (graph.OrbitCamera.WorldToCanvas(kv.Value, viewSize, out Vector2 sp, out _))
                        proj[kv.Key] = sp;
                positions = proj.ContainsKey(fromMap) ? proj : graph.Layout!.Positions;
            }
            else
            {
                positions = graph.Layout!.Positions;
            }
            var candidates = new (Vector2 Dir, Key Arrow, GamepadButton Dpad)[]
            {
                (Vector2.right, Key.RightArrow, GamepadButton.DpadRight),
                (Vector2.down, Key.UpArrow, GamepadButton.DpadUp),     // screen -Y = up
                (Vector2.left, Key.LeftArrow, GamepadButton.DpadLeft),
                (Vector2.up, Key.DownArrow, GamepadButton.DpadDown),   // screen +Y = down
            };
            foreach (var c in candidates)
            {
                int target = RoomGraphNavigation.PickNearestInDirection(fromMap, positions, c.Dir);
                if (target >= 0) return (c.Dir, c.Arrow, c.Dpad, target);
            }
            return (Vector2.zero, Key.None, GamepadButton.DpadRight, -1);
        }

        /// <summary>
        /// Review B72: which rooms the arrows (and the diagonals two keys or the stick give) can reach over the live
        /// layout: from the start room, and from every room back to it (a room no cone leaves strands the cursor).
        /// </summary>
        private static string ArrowReachability(RoomGraphLayoutResult layout, int startMap)
        {
            var dirs = new Vector2[8];
            for (int d = 0; d < 8; d++)
                dirs[d] = new Vector2(Mathf.Cos(d * 45f * Mathf.Deg2Rad), Mathf.Sin(d * 45f * Mathf.Deg2Rad));
            var next = new Dictionary<int, List<int>>();
            var back = new Dictionary<int, List<int>>();
            foreach (var kv in layout.Positions) { next[kv.Key] = new List<int>(8); back[kv.Key] = new List<int>(8); }
            int stacked = 0;
            foreach (var a in layout.Positions)
            {
                foreach (var b in layout.Positions)
                    if (a.Key < b.Key && (a.Value - b.Value).sqrMagnitude < 1e-6f) stacked++;
                for (int d = 0; d < 8; d++)
                {
                    int to = RoomGraphNavigation.PickNearestInDirection(a.Key, layout.Positions, dirs[d]);
                    if (to >= 0 && !next[a.Key].Contains(to)) { next[a.Key].Add(to); back[to].Add(a.Key); }
                }
            }
            int Reach(Dictionary<int, List<int>> g, List<int>? missing)
            {
                var seen = new HashSet<int> { startMap };
                var queue = new Queue<int>();
                queue.Enqueue(startMap);
                while (queue.Count > 0)
                    foreach (int n in g[queue.Dequeue()])
                        if (seen.Add(n)) queue.Enqueue(n);
                if (missing != null)
                    foreach (var kv in layout.Positions)
                        if (!seen.Contains(kv.Key)) missing.Add(kv.Key);
                return seen.Count;
            }
            var unreached = new List<int>();
            var stranded = new List<int>();
            int forward = Reach(next, unreached);
            int backward = Reach(back, stranded);
            unreached.Sort();
            stranded.Sort();
            string Few(List<int> v) => v.Count == 0 ? "none" : string.Join(",", v.GetRange(0, Math.Min(12, v.Count)));
            return $"arrow reachability over {layout.Positions.Count} rooms from #{startMap}: reached {forward} " +
                $"(unreached {unreached.Count}: {Few(unreached)}), back to it from {backward} " +
                $"(stranded {stranded.Count}: {Few(stranded)}), stacked pairs {stacked}";
        }

        private static IEnumerator WaitForWarpSettle(RoomGraphView graph)
        {
            double began = Time.realtimeSinceStartupAsDouble;
            yield return null;
            while (graph.WarpReasonLabel != null
                && graph.WarpReasonLabel.text.StartsWith("Checking", StringComparison.Ordinal)
                && Time.realtimeSinceStartupAsDouble - began < StepLimit)
            {
                yield return null;
            }
        }

        private IEnumerator RunKeysPath(GameHost host, RoomGraphView graph, int currentMap, string? shots)
        {
            // Starts in 3D view with current room selected and hover card shown.
            if (!graph.Is3DMode)
            { Finish(false, "expected 3D view as default on open"); yield break; }
            if (graph.CursorMap != currentMap)
            { Finish(false, $"expected initial selected room {currentMap}, got {graph.CursorMap}"); yield break; }
            if (!graph.HoverCardVisible)
            { Finish(false, "expected hover card visible for initial selected room"); yield break; }
            if (graph.InputState != RoomGraphInputState.Graph)
            { Finish(false, $"expected Graph state on open, got {graph.InputState}"); yield break; }

            var pick = FindAnyDirectionalNeighbor(graph, currentMap);
            if (pick.TargetMap < 0) { Finish(false, $"no directional neighbour found from map {currentMap}"); yield break; }

            // 1. Move selection by arrow key to the known neighbour in 3D.
            yield return Tap(pick.ArrowKey);
            if (graph.CursorMap == currentMap || graph.CursorMap < 0)
            { Finish(false, $"arrow {pick.ArrowKey} did not move selection from {currentMap} (cursor={graph.CursorMap})"); yield break; }
            int selectedNeighbor = graph.CursorMap;
            if (!graph.HoverCardVisible)
            { Finish(false, "hover card hidden after arrow selection move"); yield break; }
            string graphHint = graph.HintLabel?.text ?? "";
            if (!graphHint.Contains("Enter: card") || !graphHint.Contains("/: search") || !graphHint.Contains("Tab: 2D"))
            { Finish(false, $"unexpected keyboard 3D graph hint: '{graphHint}'"); yield break; }
            Say($"ok   arrow {pick.ArrowKey} selected #{selectedNeighbor} ({graph.Model!.RoomsByMap[selectedNeighbor].DisplayName}) in 3D; hint='{graphHint}'");
            yield return Shot(shots, "graph-keys-selection.png");
            if (_finished) yield break;

            // Verify keyboard zoom in 3D (PageUp zooms in = smaller orbit distance, PageDown zooms out); - stays withheld.
            float d0 = graph.OrbitCamera.DesiredDistance;
            yield return Tap(Key.PageUp);
            float d1 = graph.OrbitCamera.DesiredDistance;
            if (d1 >= d0 * 0.95f) { Finish(false, $"PageUp did not zoom in in 3D ({d0:F2} -> {d1:F2})"); yield break; }
            yield return Tap(Key.PageDown);
            float d2 = graph.OrbitCamera.DesiredDistance;
            if (d2 <= d1 * 1.05f) { Finish(false, $"PageDown did not zoom out in 3D ({d1:F2} -> {d2:F2})"); yield break; }
            if (FfxuKeys.Withheld(Key.Minus))
            {
                yield return Tap(Key.Minus);
                if (Mathf.Abs(graph.OrbitCamera.DesiredDistance - d2) > 1e-3f)
                { Finish(false, $"- (the FPS display's key) zoomed the 3D graph ({d2:F2} -> {graph.OrbitCamera.DesiredDistance:F2})"); yield break; }
            }
            Say($"ok   keyboard 3D zoom dist {d0:F2} -> {d1:F2} -> {d2:F2}; - left alone ({graph.OrbitCamera.DesiredDistance:F2})");

            // 2. Open details card with Enter.
            yield return Tap(Key.Enter);
            if (!graph.DetailsCardVisible || graph.SelectedMap != selectedNeighbor || graph.InputState != RoomGraphInputState.Card)
            { Finish(false, $"Enter did not open details card for #{selectedNeighbor} (visible={graph.DetailsCardVisible}, selected={graph.SelectedMap}, state={graph.InputState})"); yield break; }
            string cardHint = graph.HintLabel?.text ?? "";
            if (!cardHint.Contains("Enter: apply") || !cardHint.Contains("Esc: back"))
            { Finish(false, $"unexpected keyboard card hint: '{cardHint}'"); yield break; }

            // Tab switches to 2D while keeping selection and card, then Tab back to 3D.
            yield return Tap(Key.Tab);
            if (graph.Is3DMode || graph.SelectedMap != selectedNeighbor || !graph.DetailsCardVisible)
            { Finish(false, $"Tab to 2D from card failed (is3D={graph.Is3DMode}, selected={graph.SelectedMap}, card={graph.DetailsCardVisible})"); yield break; }
            yield return Tap(Key.Tab);
            if (!graph.Is3DMode || graph.SelectedMap != selectedNeighbor || !graph.DetailsCardVisible)
            { Finish(false, $"Tab back to 3D from card failed (is3D={graph.Is3DMode}, selected={graph.SelectedMap}, card={graph.DetailsCardVisible})"); yield break; }

            // Walk card rows with Down/Up, then walk to Warp.
            if (graph.CardRowCount > 1)
            {
                int rowBefore = graph.CardRowIndex;
                yield return Tap(Key.DownArrow);
                if (graph.CardRowIndex == rowBefore) { Finish(false, "DownArrow did not advance card row"); yield break; }
            }
            for (int step = 0; step < graph.CardRowCount + 2 && graph.FocusedCardRowKind != RoomGraphCardRowKind.Warp; step++)
                yield return Tap(Key.DownArrow);
            if (graph.FocusedCardRowKind != RoomGraphCardRowKind.Warp)
            { Finish(false, $"could not walk to Warp row on card (focused={graph.FocusedCardRowKind})"); yield break; }

            yield return WaitForWarpSettle(graph);
            bool warpOffered = graph.WarpButton != null && graph.WarpButton.enabledSelf;
            string reason = graph.WarpReasonLabel?.text ?? "";
            if (!warpOffered && string.IsNullOrWhiteSpace(reason))
            { Finish(false, "Warp is disabled without a refusal reason"); yield break; }
            if (graph.WarpWarningLabel == null || !graph.WarpWarningLabel.text.Contains("story progress"))
            { Finish(false, "Warp warning text missing on card"); yield break; }
            Say($"ok   card opened for #{selectedNeighbor}, Tab 3D<->2D kept card, walked to Warp (offered={warpOffered}, reason='{reason}'); hint='{cardHint}'");
            yield return Shot(shots, "graph-keys-card-warp.png");
            if (_finished) yield break;

            // 3. First Esc unpins the card (graph stays open); second Esc closes the graph.
            yield return Tap(Key.Escape);
            if (graph.DetailsCardVisible || !graph.IsOpen || graph.InputState != RoomGraphInputState.Graph)
            { Finish(false, $"first Esc should unpin card and keep graph open (card={graph.DetailsCardVisible}, open={graph.IsOpen}, state={graph.InputState})"); yield break; }

            yield return Tap(Key.Escape);
            double began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsOpen || RoomGraphView.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "second Esc did not close Room graph / release input"); yield break; }
                yield return null;
            }
            if (host.Captured) { Finish(false, "game input remained captured after second Esc"); yield break; }
            if (host.View.Current is not { World: { PlayerControl: true } })
            { Finish(false, "game did not have player control after closing Room graph"); yield break; }

            Finish(true, $"graph-keys (3D): {currentMap} -> {selectedNeighbor} via {pick.ArrowKey}, 3D zoom, Tab 2D/3D, card walked to Warp (offered={warpOffered}), Esc x2 closed with control");
        }

        private IEnumerator RunPadPath(GameHost host, RoomGraphView graph, int currentMap, string? shots)
        {
            if (!graph.Is3DMode)
            { Finish(false, "expected 3D view as default on open for pad path"); yield break; }
            if (graph.CursorMap != currentMap)
            { Finish(false, $"expected initial selected room {currentMap}, got {graph.CursorMap}"); yield break; }

            var pick = FindAnyDirectionalNeighbor(graph, currentMap);
            if (pick.TargetMap < 0) { Finish(false, $"no directional neighbour found from map {currentMap}"); yield break; }

            // 1. Move selection by pad D-pad -> switches hints to 3D pad glyphs.
            yield return TapPad(pick.DpadButton);
            if (graph.CursorMap == currentMap || graph.CursorMap < 0)
            { Finish(false, $"pad {pick.DpadButton} did not move selection from {currentMap} (cursor={graph.CursorMap})"); yield break; }
            int selectedNeighbor = graph.CursorMap;
            if (graph.ActivePromptDevice == PromptDevice.Keyboard)
            { Finish(false, "hint device did not switch to pad after D-pad input"); yield break; }
            string padGraphHint = graph.HintLabel?.text ?? "";
            if (!padGraphHint.Contains("R-stick: orbit") || !padGraphHint.Contains("A: card"))
            { Finish(false, $"unexpected pad 3D graph hint: '{padGraphHint}'"); yield break; }
            Say($"ok   pad {pick.DpadButton} selected #{selectedNeighbor} in 3D; hint='{padGraphHint}'");
            yield return Shot(shots, "graph-pad-selection.png");
            if (_finished) yield break;

            // 2. Right stick 3D orbit + trigger 3D zoom + West (Fit) + RB (Current) + LB (2D/3D toggle).
            float yawBefore = graph.OrbitCamera.DesiredYawDeg;
            SendPad(new GamepadState { rightStick = new Vector2(0.9f, 0f) });
            yield return _input.WaitSeconds(0.20);
            SendPad(new GamepadState());
            yield return _input.WaitSeconds(SelfTestInput.DefaultReleaseSeconds);
            if (Mathf.Abs(Mathf.DeltaAngle(yawBefore, graph.OrbitCamera.DesiredYawDeg)) < 4f)
            { Finish(false, $"right stick did not orbit 3D camera ({yawBefore:F1} -> {graph.OrbitCamera.DesiredYawDeg:F1})"); yield break; }

            float distBefore = graph.OrbitCamera.DesiredDistance;
            SendPad(new GamepadState { rightTrigger = 0.95f });
            yield return _input.WaitSeconds(0.22);
            SendPad(new GamepadState());
            yield return _input.WaitSeconds(SelfTestInput.DefaultReleaseSeconds);
            if (graph.OrbitCamera.DesiredDistance >= distBefore * 0.95f)
            { Finish(false, $"right trigger did not zoom in 3D ({distBefore:F2} -> {graph.OrbitCamera.DesiredDistance:F2})"); yield break; }

            yield return TapPad(GamepadButton.West); // Fit all of Spira
            float fitDist = graph.OrbitCamera.DesiredDistance;
            yield return TapPad(GamepadButton.RightShoulder); // Centre on current (RB/R1; R3 is the room map's)
            if (graph.CursorMap != currentMap)
            { Finish(false, $"RB did not centre/select current map {currentMap} (got {graph.CursorMap})"); yield break; }
            // Verify LB switches 3D -> 2D and back cleanly.
            yield return TapPad(GamepadButton.LeftShoulder);
            if (graph.Is3DMode) { Finish(false, "pad LB did not switch from 3D to 2D"); yield break; }
            yield return TapPad(GamepadButton.LeftShoulder);
            if (!graph.Is3DMode) { Finish(false, "pad LB did not switch back to 3D"); yield break; }
            if (RoomMap.MapView.Instance is { } roomMap && roomMap.State.HoldsGame)
            { Finish(false, "a room graph pad key opened the room map under it"); yield break; }
            Say($"ok   pad 3D orbit/zoom/fit({fitDist:F1})/RB current({graph.OrbitCamera.DesiredDistance:F1})/LB toggle verified");

            // Move to a neighbour via left stick (negate screen Y for pad stick Y).
            var stickPick = FindAnyDirectionalNeighbor(graph, currentMap);
            Vector2 stickDir = new Vector2(stickPick.Dir.x, -stickPick.Dir.y);
            SendPad(new GamepadState { leftStick = stickDir });
            yield return _input.WaitSeconds(SelfTestInput.DefaultHoldSeconds);
            SendPad(new GamepadState());
            yield return _input.WaitUntil(() => graph.CursorMap != currentMap && graph.CursorMap >= 0, 1.0);
            if (graph.CursorMap == currentMap || graph.CursorMap < 0)
            { Finish(false, $"left stick did not select a neighbour from #{currentMap} (got {graph.CursorMap})"); yield break; }
            int padCardTarget = graph.CursorMap;

            // 3. Pad South opens card; D-pad walks to Warp.
            yield return TapPad(GamepadButton.South);
            if (!graph.DetailsCardVisible || graph.SelectedMap != padCardTarget || graph.InputState != RoomGraphInputState.Card)
            { Finish(false, $"pad South did not open card for #{padCardTarget}"); yield break; }
            string padCardHint = graph.HintLabel?.text ?? "";
            if (!padCardHint.Contains("A: apply") || !padCardHint.Contains("B: back"))
            { Finish(false, $"unexpected pad card hint: '{padCardHint}'"); yield break; }

            if (graph.CardRowCount > 1)
            {
                int rowBefore = graph.CardRowIndex;
                yield return TapPad(GamepadButton.DpadDown);
                if (graph.CardRowIndex == rowBefore) { Finish(false, "pad D-pad Down did not walk card rows"); yield break; }
            }
            for (int step = 0; step < graph.CardRowCount + 2 && graph.FocusedCardRowKind != RoomGraphCardRowKind.Warp; step++)
                yield return TapPad(GamepadButton.DpadDown);
            if (graph.FocusedCardRowKind != RoomGraphCardRowKind.Warp)
            { Finish(false, $"pad could not walk to Warp row (focused={graph.FocusedCardRowKind})"); yield break; }

            yield return WaitForWarpSettle(graph);
            bool warpOffered = graph.WarpButton != null && graph.WarpButton.enabledSelf;
            string reason = graph.WarpReasonLabel?.text ?? "";
            if (!warpOffered && string.IsNullOrWhiteSpace(reason))
            { Finish(false, "Warp disabled without reason on pad card"); yield break; }
            Say($"ok   pad card opened for #{padCardTarget}, walked to Warp (offered={warpOffered}, reason='{reason}'); hint='{padCardHint}'");
            yield return Shot(shots, "graph-pad-card-warp.png");
            if (_finished) yield break;

            // 4. Pad East once unpins card; second East closes graph.
            yield return TapPad(GamepadButton.East);
            if (graph.DetailsCardVisible || !graph.IsOpen || graph.InputState != RoomGraphInputState.Graph)
            { Finish(false, $"first pad East should unpin card (card={graph.DetailsCardVisible}, open={graph.IsOpen})"); yield break; }

            yield return TapPad(GamepadButton.East);
            double began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsOpen || RoomGraphView.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "second pad East did not close Room graph"); yield break; }
                yield return null;
            }
            RemoveVirtualPad();
            if (host.Captured) { Finish(false, "game input remained captured after pad close"); yield break; }
            if (host.View.Current is not { World: { PlayerControl: true } })
            { Finish(false, "game did not have player control after pad close"); yield break; }

            Finish(true, $"graph-pad (3D): {currentMap} -> {padCardTarget}, right-stick orbit, trigger zoom, X fit, RB current, LB 2D/3D, card Warp (offered={warpOffered}), B x2 closed with control");
        }

        private static double Mean(List<double> v)
        {
            if (v.Count == 0) return 0;
            double sum = 0;
            for (int i = 0; i < v.Count; i++) sum += v[i];
            return sum / v.Count;
        }

        private static double Pct(List<double> v, double p)
        {
            if (v.Count == 0) return 0;
            var copy = new List<double>(v);
            copy.Sort();
            int idx = Mathf.Clamp((int)Math.Ceiling(copy.Count * p) - 1, 0, copy.Count - 1);
            return copy[idx];
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            _input.Dispose();
            if (pass) Debug.Log($"ffx selftest room-graph PASS: {detail}");
            else Debug.LogError($"ffx selftest room-graph FAIL: {detail}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
