// FFXU (lane B64, room-graph): automated player self-test (--selftest-room-graph).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-room-graph --devsave=7 --assume-focus [--room-graph-shots=DIR]</c>.
    /// Waits for player control in the field, opens the debug launcher with <c>~</c>, chooses "Room graph",
    /// waits for off-thread data + layout, verifies room/edge/region counts, current room marking, disk cache,
    /// search, and open pan cost, saves pictures (whole graph, Besaid zoomed, hover+details card), and closes with Esc.
    /// </summary>
    [DefaultExecutionOrder(1110)]
    internal sealed class RoomGraphSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private const double LoadLimit = 25.0;
        private const int PanMeasureFrames = 90;

        private Keyboard? _keys;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-room-graph"))
                new GameObject("Room graph self-test").AddComponent<RoomGraphSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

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
