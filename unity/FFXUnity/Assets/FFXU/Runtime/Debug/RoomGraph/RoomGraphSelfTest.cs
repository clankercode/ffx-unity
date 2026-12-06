// FFXU (lane B64, room-graph): automated player self-test (--selftest-room-graph).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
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
        private const int PanMeasureFrames = 90;

        private Keyboard? _keys;
        private Gamepad? _pad;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-room-graph"))
                new GameObject("Room graph self-test").AddComponent<RoomGraphSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy() => RemoveVirtualPad();

        private static void Say(string what) => Debug.Log($"ffx selftest room-graph: {what}");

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

        private IEnumerator Tap(Key key)
        {
            Press(key);
            for (int i = 0; i < 3; i++) yield return null;
            Press();
            for (int i = 0; i < 3; i++) yield return null;
        }

        private void SendPad(GamepadState state)
        {
            if (_pad == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _pad = InputSystem.AddDevice<Gamepad>();
            }
            _pad.MakeCurrent();
            InputSystem.QueueStateEvent(_pad, state);
        }

        private IEnumerator TapPad(GamepadButton button)
        {
            SendPad(new GamepadState().WithButton(button));
            for (int i = 0; i < 3; i++) yield return null;
            SendPad(new GamepadState());
            for (int i = 0; i < 3; i++) yield return null;
        }

        private void RemoveVirtualPad()
        {
            if (_pad != null)
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState());
                InputSystem.RemoveDevice(_pad);
                _pad = null;
            }
        }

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

            // 3. Pictures: whole world graph, Besaid zoomed, hover+details card.
            graph.FitAll();
            yield return Shot(shots, "room-graph-whole.png");
            if (_finished) yield break;

            graph.FocusRegion("besaid");
            yield return Shot(shots, "room-graph-besaid.png");
            if (_finished) yield break;

            graph.CenterOnRoom(currentMap, 1.45f);
            graph.SelectRoom(currentMap);
            graph.HoverRoomForTest(currentMap);
            yield return null;
            if (!graph.HoverCardVisible || !graph.DetailsCardVisible)
            { Finish(false, $"expected hover ({graph.HoverCardVisible}) and details ({graph.DetailsCardVisible}) cards visible"); yield break; }
            yield return Shot(shots, "room-graph-hover.png");
            if (_finished) yield break;

            // Clear hover & details, then measure open pan cost (Painter2D draw + pooled label sync) over 90 frames.
            graph.HoverRoomForTest(-1);
            graph.SelectRoom(-1);
            graph.FitAll();
            for (int i = 0; i < 6; i++) yield return null;

            var drawSamples = new List<double>(PanMeasureFrames);
            var labelSamples = new List<double>(PanMeasureFrames);
            var totalSamples = new List<double>(PanMeasureFrames);
            for (int i = 0; i < PanMeasureFrames; i++)
            {
                float dx = (i < PanMeasureFrames / 2 ? 4f : -4f);
                float dy = (i % 2 == 0 ? 1.5f : -1.5f);
                graph.PanByScreenDelta(new Vector2(dx, dy));
                yield return null;
                drawSamples.Add(graph.LastDrawMs);
                labelSamples.Add(graph.LastLabelSyncMs);
                totalSamples.Add(graph.LastDrawMs + graph.LastLabelSyncMs);
            }
            Say($"open-cost ({Screen.width}x{Screen.height}, {PanMeasureFrames} pan frames): " +
                $"draw mean={Mean(drawSamples):F3}ms p95={Pct(drawSamples, 0.95):F3}ms, " +
                $"labels mean={Mean(labelSamples):F3}ms p95={Pct(labelSamples, 0.95):F3}ms, " +
                $"total mean={Mean(totalSamples):F3}ms p95={Pct(totalSamples, 0.95):F3}ms");

            // 4. Close with Esc and verify input released.
            yield return Tap(Key.Escape);
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsOpen || RoomGraphView.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Esc did not close Room graph / release input"); yield break; }
                yield return null;
            }
            if (host.Captured) { Finish(false, "game input remained captured after closing Room graph"); yield break; }

            Finish(true, $"{Screen.width}x{Screen.height}: {model.Rooms.Count} rooms, {model.Edges.Count} edges, {layout.Regions.Count} regions, current map {currentMap} marked, cache valid, Esc closed");
        }

        private static (Vector2 Dir, Key ArrowKey, GamepadButton DpadButton, int TargetMap) FindAnyDirectionalNeighbor(
            RoomGraphLayoutResult layout,
            int fromMap)
        {
            var candidates = new (Vector2 Dir, Key Arrow, GamepadButton Dpad)[]
            {
                (Vector2.right, Key.RightArrow, GamepadButton.DpadRight),
                (Vector2.down, Key.UpArrow, GamepadButton.DpadUp),     // screen -Y = up
                (Vector2.left, Key.LeftArrow, GamepadButton.DpadLeft),
                (Vector2.up, Key.DownArrow, GamepadButton.DpadDown),   // screen +Y = down
            };
            foreach (var c in candidates)
            {
                int target = RoomGraphNavigation.PickNearestInDirection(fromMap, layout.Positions, c.Dir);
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
            // Starts with current room selected and hover card shown.
            if (graph.CursorMap != currentMap)
            { Finish(false, $"expected initial selected room {currentMap}, got {graph.CursorMap}"); yield break; }
            if (!graph.HoverCardVisible)
            { Finish(false, "expected hover card visible for initial selected room"); yield break; }
            if (graph.InputState != RoomGraphInputState.Graph)
            { Finish(false, $"expected Graph state on open, got {graph.InputState}"); yield break; }

            var pick = FindAnyDirectionalNeighbor(graph.Layout!, currentMap);
            if (pick.TargetMap < 0) { Finish(false, $"no directional neighbour found from map {currentMap}"); yield break; }

            // 1. Move selection by arrow key to the known neighbour.
            yield return Tap(pick.ArrowKey);
            if (graph.CursorMap != pick.TargetMap)
            { Finish(false, $"arrow {pick.ArrowKey} moved selection to {graph.CursorMap}, expected {pick.TargetMap}"); yield break; }
            if (!graph.HoverCardVisible)
            { Finish(false, "hover card hidden after arrow selection move"); yield break; }
            string graphHint = graph.HintLabel?.text ?? "";
            if (!graphHint.Contains("Enter: card") || !graphHint.Contains("/: search"))
            { Finish(false, $"unexpected keyboard graph hint: '{graphHint}'"); yield break; }
            Say($"ok   arrow {pick.ArrowKey} selected #{pick.TargetMap} ({graph.Model!.RoomsByMap[pick.TargetMap].DisplayName}); hint='{graphHint}'");
            yield return Shot(shots, "graph-keys-selection.png");
            if (_finished) yield break;

            // Verify keyboard zoom around selection (PageUp zooms in, PageDown out); - is the FPS display's key and must
            // neither zoom nor flip the HUD while the graph holds the input (review B72).
            float z0 = graph.Zoom;
            yield return Tap(Key.PageUp);
            float z1 = graph.Zoom;
            if (z1 <= z0 * 1.05f) { Finish(false, $"PageUp did not zoom in ({z0:F3} -> {z1:F3})"); yield break; }
            yield return Tap(Key.PageDown);
            float z2 = graph.Zoom;
            if (z2 >= z1 * 0.95f) { Finish(false, $"PageDown did not zoom out ({z1:F3} -> {z2:F3})"); yield break; }
            if (FfxuKeys.Withheld(Key.Minus))
            {
                yield return Tap(Key.Minus);
                if (Mathf.Abs(graph.Zoom - z2) > 1e-4f) { Finish(false, $"- (the FPS display's key) zoomed the graph ({z2:F3} -> {graph.Zoom:F3})"); yield break; }
            }
            Say($"ok   keyboard zoom {z0:F2} -> {z1:F2} -> {z2:F2}; - left alone ({graph.Zoom:F2})");

            // 2. Open details card with Enter.
            yield return Tap(Key.Enter);
            if (!graph.DetailsCardVisible || graph.SelectedMap != pick.TargetMap || graph.InputState != RoomGraphInputState.Card)
            { Finish(false, $"Enter did not open details card for #{pick.TargetMap} (visible={graph.DetailsCardVisible}, selected={graph.SelectedMap}, state={graph.InputState})"); yield break; }
            string cardHint = graph.HintLabel?.text ?? "";
            if (!cardHint.Contains("Enter: apply") || !cardHint.Contains("Esc: back"))
            { Finish(false, $"unexpected keyboard card hint: '{cardHint}'"); yield break; }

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
            Say($"ok   card opened for #{pick.TargetMap}, walked to Warp (offered={warpOffered}, reason='{reason}'); hint='{cardHint}'");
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

            Finish(true, $"graph-keys: {currentMap} -> {pick.TargetMap} via {pick.ArrowKey}, card walked to Warp (offered={warpOffered}), Esc x2 closed with control");
        }

        private IEnumerator RunPadPath(GameHost host, RoomGraphView graph, int currentMap, string? shots)
        {
            if (graph.CursorMap != currentMap)
            { Finish(false, $"expected initial selected room {currentMap}, got {graph.CursorMap}"); yield break; }

            var pick = FindAnyDirectionalNeighbor(graph.Layout!, currentMap);
            if (pick.TargetMap < 0) { Finish(false, $"no directional neighbour found from map {currentMap}"); yield break; }

            // 1. Move selection by pad D-pad -> switches hints to pad glyphs.
            yield return TapPad(pick.DpadButton);
            if (graph.CursorMap != pick.TargetMap)
            { Finish(false, $"pad {pick.DpadButton} moved selection to {graph.CursorMap}, expected {pick.TargetMap}"); yield break; }
            if (graph.ActivePromptDevice == PromptDevice.Keyboard)
            { Finish(false, "hint device did not switch to pad after D-pad input"); yield break; }
            string padGraphHint = graph.HintLabel?.text ?? "";
            if (!padGraphHint.Contains("R-stick: pan") || !padGraphHint.Contains("A: card"))
            { Finish(false, $"unexpected pad graph hint: '{padGraphHint}'"); yield break; }
            Say($"ok   pad {pick.DpadButton} selected #{pick.TargetMap}; hint='{padGraphHint}'");
            yield return Shot(shots, "graph-pad-selection.png");
            if (_finished) yield break;

            // Review B72: what the main thread allocates a frame with the graph open, idle and while the right stick pans
            // (the hover card follows the cursor's room then).
            const int AllocFrames = 60;
            long idleBytes = 0, panBytes = 0;
            double panDraw = 0, panLabels = 0;
            // The managed heap's growth (the player's thread counter and the frame GC recorder both read 0 here); a
            // collection in the window shows as a drop and is skipped.
            for (int i = 0; i < 4; i++) yield return null;
            long last = GC.GetTotalMemory(false);
            for (int i = 0; i < AllocFrames; i++)
            {
                yield return null;
                long now = GC.GetTotalMemory(false);
                if (now > last) idleBytes += now - last;
                last = now;
            }
            SendPad(new GamepadState { rightStick = new Vector2(0.5f, 0.25f) });
            for (int i = 0; i < 4; i++) yield return null;
            last = GC.GetTotalMemory(false);
            for (int i = 0; i < AllocFrames; i++)
            {
                yield return null;
                long now = GC.GetTotalMemory(false);
                if (now > last) panBytes += now - last;
                last = now;
                panDraw += graph.LastDrawMs;
                panLabels += graph.LastLabelSyncMs;
            }
            SendPad(new GamepadState());
            for (int i = 0; i < 3; i++) yield return null;
            Say($"stick-pan alloc (managed heap growth, whole process, {AllocFrames} frames each): open idle {idleBytes / 1024.0 / AllocFrames:F2} KB/frame, " +
                $"right-stick pan {panBytes / 1024.0 / AllocFrames:F2} KB/frame (hover card {(graph.HoverCardVisible ? "shown" : "hidden")}); " +
                $"pan draw mean {panDraw / AllocFrames:F3} ms, labels mean {panLabels / AllocFrames:F3} ms");

            // 2. Right stick pan + trigger zoom + West (Fit) + R3 (Current).
            Vector2 panBefore = graph.Pan;
            SendPad(new GamepadState { rightStick = new Vector2(0.9f, 0f) });
            for (int i = 0; i < 8; i++) yield return null;
            SendPad(new GamepadState());
            for (int i = 0; i < 2; i++) yield return null;
            if (Vector2.Distance(graph.Pan, panBefore) < 5f)
            { Finish(false, $"right stick did not pan camera ({panBefore} -> {graph.Pan})"); yield break; }

            float zoomBefore = graph.Zoom;
            SendPad(new GamepadState { rightTrigger = 0.95f });
            for (int i = 0; i < 10; i++) yield return null;
            SendPad(new GamepadState());
            for (int i = 0; i < 2; i++) yield return null;
            if (graph.Zoom <= zoomBefore * 1.04f)
            { Finish(false, $"right trigger did not zoom in ({zoomBefore:F3} -> {graph.Zoom:F3})"); yield break; }

            yield return TapPad(GamepadButton.West); // Fit all
            float fitZoom = graph.Zoom;
            yield return TapPad(GamepadButton.RightShoulder); // Centre on current (RB/R1; R3 is the room map's)
            if (graph.CursorMap != currentMap)
            { Finish(false, $"RB did not centre/select current map {currentMap} (got {graph.CursorMap})"); yield break; }
            // Review B72: the graph's pad keys must not open the room map under it (R3 is the room map's toggle, which
            // the room map reads whoever holds the input). Seen only with --minimap=on: automated runs switch it off.
            if (RoomMap.MapView.Instance is { } roomMap && roomMap.State.HoldsGame)
            { Finish(false, "a room graph pad key opened the room map under it"); yield break; }
            Say($"ok   pad pan/zoom/fit({fitZoom:F2})/RB current({graph.Zoom:F2}) verified");

            // Move back to neighbour via left stick (negate screen Y for pad stick Y).
            Vector2 stickDir = new Vector2(pick.Dir.x, -pick.Dir.y);
            SendPad(new GamepadState { leftStick = stickDir });
            for (int i = 0; i < 4; i++) yield return null;
            SendPad(new GamepadState());
            for (int i = 0; i < 3; i++) yield return null;
            if (graph.CursorMap != pick.TargetMap)
            { Finish(false, $"left stick did not select #{pick.TargetMap} (got {graph.CursorMap})"); yield break; }

            // 3. Pad South opens card; D-pad walks to Warp.
            yield return TapPad(GamepadButton.South);
            if (!graph.DetailsCardVisible || graph.SelectedMap != pick.TargetMap || graph.InputState != RoomGraphInputState.Card)
            { Finish(false, $"pad South did not open card for #{pick.TargetMap}"); yield break; }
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
            Say($"ok   pad card opened for #{pick.TargetMap}, walked to Warp (offered={warpOffered}, reason='{reason}'); hint='{padCardHint}'");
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

            Finish(true, $"graph-pad: {currentMap} -> {pick.TargetMap}, right-stick pan, trigger zoom, X fit, RB current, card Warp (offered={warpOffered}), B x2 closed with control");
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
            if (pass) Debug.Log($"ffx selftest room-graph PASS: {detail}");
            else Debug.LogError($"ffx selftest room-graph FAIL: {detail}");
#if !UNITY_EDITOR
            Application.Quit(pass ? 0 : 1);
#endif
        }
    }
}
