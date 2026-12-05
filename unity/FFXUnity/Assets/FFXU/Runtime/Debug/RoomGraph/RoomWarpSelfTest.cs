// FFXU (lane B66, room-warp): automated player self-test (--selftest-room-warp).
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
    /// <c>--selftest-room-warp --devsave=7 --assume-focus [--room-warp-shots=DIR] [--room-warp-list=M1,M2,...]</c>.
    /// <para>Default mode: waits for field control on Besaid beach (map 70), opens the debug launcher with <c>~</c>,
    /// chooses Room graph, selects Besaid village (<c>bsvr00</c>, map 17), clicks Warp here, verifies the graph closes,
    /// input hold releases, the room changes to 17 with leader control, and saves a picture; repeats to Kilika Port
    /// (<c>ptkl00</c>, map 139); then checks refused room 3 via both the pre-check and <c>RequestMapJump</c>.</para>
    /// <para>With <c>--room-warp-list=M1,M2,...</c>: warps from the starting developer save to each listed map in turn,
    /// logging room reached, control, party/actor counts, audio, and any stall (reloading the devsave between hops if
    /// a room left the player without control).</para>
    /// <para>With <c>--room-warp-refusals</c> (lane B66's review): the live gate in each unsafe state. From save 7 on the
    /// beach: the field menu (V) open; then a warp to Kilika port (139), whose arrival scene opens dialogs; then a battle
    /// (<c>--battle=F,G,N</c>, default 8,0,4). In each it reads the card's answer and calls <c>RequestMapJump</c> to
    /// Besaid village (17); a refusal must name the state and the room must not change. A picture each, when asked.</para>
    /// </summary>
    [DefaultExecutionOrder(1112)]
    internal sealed class RoomWarpSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private const double LoadLimit = 25.0;
        private const double VisualSettleLimit = 10.0;
        private const int BesaidVillageMap = 17; // bsvr0000
        private const int SecondRegionMapDefault = 104; // luca0100 (Luca - Square; safe with control from devsave 7)
        private const int RefusedCrashMap = 3;   // empty name in eventid.bin

        private Keyboard? _keys;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-room-warp"))
                new GameObject("Room warp self-test").AddComponent<RoomWarpSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest room-warp: {what}");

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
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
            && Ui.Instance is { Pause: { Warm: true } };

        private IEnumerator WaitForField(double deadline, int expectedMap = -1)
        {
            double readySince = -1;
            uint lastUpdate = 0;
            double lastUpdateAt = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (GameHost.Instance?.View.Current is { } cur)
                {
                    if (cur.Update != lastUpdate) { lastUpdate = cur.Update; lastUpdateAt = now; }
                    else if (now - lastUpdateAt > 5.0) { Finish(false, $"field wait stalled: no game update for 5 s (update {lastUpdate})"); yield break; }
                }
                if (Ready() && (expectedMap < 0 || GameHost.Instance!.View.Current!.World.Map == expectedMap))
                {
                    if (readySince < 0) readySince = now;
                }
                else readySince = -1;
                if (readySince >= 0 && now - readySince > 1.0) yield break;
                yield return null;
            }
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 8; i++) yield return null;
            Texture2D rgba = null!;
            Color32[] px = Array.Empty<Color32>();
            double meanLuma = 0.0;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (attempt > 0)
                {
                    Destroy(rgba);
                    for (int i = 0; i < 15; i++) yield return null;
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

        private IEnumerator OpenGraphViaLauncher(DebugLauncher launcher, RoomGraphView graph)
        {
            yield return Tap(Key.Backquote);
            double began = Time.realtimeSinceStartupAsDouble;
            while (!launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "~ did not open debug launcher"); yield break; }
                yield return null;
            }
            if (!launcher.Choose("room-graph")) { Finish(false, "could not choose 'room-graph' entry"); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            while (!graph.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Room graph did not open"); yield break; }
                yield return null;
            }
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsLoading || graph.Model == null || graph.Layout == null)
            {
                if (!string.IsNullOrEmpty(graph.LoadError)) { Finish(false, $"room graph load error: {graph.LoadError}"); yield break; }
                if (Time.realtimeSinceStartupAsDouble - began > LoadLimit) { Finish(false, "room graph load timed out"); yield break; }
                yield return null;
            }
        }

        private IEnumerator WaitForVisualSettle(GameHost host, int expectedMap)
        {
            double began = Time.realtimeSinceStartupAsDouble;
            uint lastUpdate = host.View.Current?.Update ?? 0;
            double lastUpdateAt = began;
            while (Time.realtimeSinceStartupAsDouble - began < VisualSettleLimit)
            {
                var snap = host.View.Current;
                if (snap != null)
                {
                    if (snap.Update != lastUpdate) { lastUpdate = snap.Update; lastUpdateAt = Time.realtimeSinceStartupAsDouble; }
                    else if (Time.realtimeSinceStartupAsDouble - lastUpdateAt > 5.0) yield break;
                    bool levelMatches = string.IsNullOrEmpty(snap.World.Level)
                        || !snap.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                        || StateView3D.Instance == null
                        || string.Equals(StateView3D.Instance.MapLevel, snap.World.Level, StringComparison.Ordinal);
                    if (snap.World.Map == expectedMap && snap.World.PlayerControl && levelMatches)
                    {
                        for (int i = 0; i < 12; i++) yield return null;
                        yield break;
                    }
                }
                yield return null;
            }
        }

        /// <summary>The card's first answer can be "checking" (the native gate is read only while asked): give it a few
        /// game updates to settle, at most <see cref="StepLimit"/>.</summary>
        private static IEnumerator WaitForWarpButton(RoomGraphView graph)
        {
            double began = Time.realtimeSinceStartupAsDouble;
            yield return null;
            while (graph.WarpReasonLabel != null && graph.WarpReasonLabel.text.StartsWith("Checking", StringComparison.Ordinal)
                && Time.realtimeSinceStartupAsDouble - began < StepLimit)
                yield return null;
        }

        private static Vector3? LeaderOrigin(GameHost host)
        {
            foreach (var f in host.View.Actors())
                if (f.Actor.Player && f.Shown) return f.Root.Origin;
            return null;
        }

        private IEnumerator VerifyLeaderWalk(GameHost host, string label, float[] walkedOut)
        {
            var start = LeaderOrigin(host);
            float farthest = start == null ? -1f : 0f;
            Press(Key.UpArrow);
            double end = Time.realtimeSinceStartupAsDouble + 0.65;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                if (start is { } a && LeaderOrigin(host) is { } b)
                    farthest = Mathf.Max(farthest, Vector3.Distance(a, b));
                yield return null;
            }
            Press();
            for (int i = 0; i < 8; i++) yield return null;
            walkedOut[0] = farthest;
            Say($"ok   {label} leader walk: {farthest:F2} units");
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            yield return WaitForField(deadline);
            if (_finished) yield break;

            var host = GameHost.Instance!;
            var game = host.Game!;
            if (DebugLauncher.Instance is not { } launcher) { Finish(false, "DebugLauncher is not installed"); yield break; }
            if (RoomGraphView.Instance is not { } graph) { Finish(false, "RoomGraphView is not installed"); yield break; }

            string? shots = GameSettings.Arg("room-warp-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d))
                : null;

            if (GameSettings.Flag("room-warp-refusals"))
            {
                yield return RunRefusals(host, launcher, graph, shots, deadline);
                yield break;
            }

            string? listArg = GameSettings.Arg("room-warp-list");
            if (!string.IsNullOrWhiteSpace(listArg))
            {
                yield return RunMatrix(host, launcher, graph, listArg!, shots, deadline);
                yield break;
            }

            int startMap = host.View.Current!.World.Map;
            Say($"in field (map {startMap}, level {host.View.Current!.World.Level}, {Screen.width}x{Screen.height})");

            // 1. Open launcher -> Room graph, select Besaid Village (bsvr00, map 17), take details-card picture, click Warp.
            yield return OpenGraphViaLauncher(launcher, graph);
            if (_finished) yield break;

            int secondMap = GameSettings.Int("room-warp-second", SecondRegionMapDefault);
            if (!graph.Model!.RoomsByMap.ContainsKey(BesaidVillageMap))
            { Finish(false, $"Besaid village (map {BesaidVillageMap}) missing from graph"); yield break; }
            if (!graph.Model.RoomsByMap.ContainsKey(secondMap))
            { Finish(false, $"second target (map {secondMap}) missing from graph"); yield break; }

            graph.CenterOnRoom(BesaidVillageMap, 1.45f);
            graph.SelectRoom(BesaidVillageMap);
            yield return WaitForWarpButton(graph);
            if (!graph.DetailsCardVisible) { Finish(false, "details card did not open for map 17"); yield break; }
            if (graph.WarpButton == null || !graph.WarpButton.enabledSelf)
            { Finish(false, $"Warp button unexpectedly disabled for map 17: {graph.WarpReasonLabel?.text}"); yield break; }
            if (graph.WarpWarningLabel == null || !graph.WarpWarningLabel.text.Contains("story progress"))
            { Finish(false, "missing story-progress warning under details card"); yield break; }
            yield return Shot(shots, "warp-card-bsvr00.png");
            if (_finished) yield break;

            int beforeCount = graph.WarpFinishedCount;
            if (!graph.TriggerWarpForTest()) { Finish(false, "TriggerWarpForTest failed for map 17"); yield break; }
            if (graph.IsOpen || RoomGraphView.Open) { Finish(false, "Room graph did not close on Warp"); yield break; }
            if (host.Captured) { Finish(false, "input hold was not released on Warp"); yield break; }

            double waitStart = Time.realtimeSinceStartupAsDouble;
            while (graph.WarpFinishedCount == beforeCount)
            {
                if (Time.realtimeSinceStartupAsDouble - waitStart > 16.0)
                { Finish(false, "warp to map 17 did not finish within 16 s"); yield break; }
                yield return null;
            }
            if (!graph.LastWarpOk) { Finish(false, $"warp to map 17 failed: {graph.LastWarpMessage}"); yield break; }
            var after1 = host.View.Current!;
            if (after1.World.Map != BesaidVillageMap || !after1.World.PlayerControl)
            { Finish(false, $"after warp 1 expected map {BesaidVillageMap} with control, got map {after1.World.Map} control={after1.World.PlayerControl}"); yield break; }
            yield return WaitForVisualSettle(host, BesaidVillageMap);
            Say($"ok   warp 1 -> map {after1.World.Map} ({after1.World.Level}), control={after1.World.PlayerControl}, actors={after1.Actors.Count}: {graph.LastWarpMessage}");
            yield return Shot(shots, "warp-1-bsvr00.png");
            if (_finished) yield break;
            float[] walked1 = new float[1];
            yield return VerifyLeaderWalk(host, "warp 1 (bsvr00)", walked1);
            if (walked1[0] < 0.5f)
            { Finish(false, $"leader did not walk after warp 1 ({walked1[0]:F2} units)"); yield break; }

            // 2. Re-open Room graph and warp across regions to second target (default: Luca - Square, luca01, map 104).
            yield return OpenGraphViaLauncher(launcher, graph);
            if (_finished) yield break;
            graph.CenterOnRoom(secondMap, 1.45f);
            graph.SelectRoom(secondMap);
            yield return WaitForWarpButton(graph);
            if (graph.WarpButton == null || !graph.WarpButton.enabledSelf)
            { Finish(false, $"Warp button unexpectedly disabled for map {secondMap}: {graph.WarpReasonLabel?.text}"); yield break; }

            beforeCount = graph.WarpFinishedCount;
            if (!graph.TriggerWarpForTest()) { Finish(false, $"TriggerWarpForTest failed for map {secondMap}"); yield break; }
            if (graph.IsOpen || RoomGraphView.Open || host.Captured)
            { Finish(false, "Room graph did not close/release input on second Warp"); yield break; }

            waitStart = Time.realtimeSinceStartupAsDouble;
            while (graph.WarpFinishedCount == beforeCount)
            {
                if (Time.realtimeSinceStartupAsDouble - waitStart > 16.0)
                { Finish(false, $"warp to map {secondMap} did not finish within 16 s"); yield break; }
                yield return null;
            }
            if (!graph.LastWarpOk) { Finish(false, $"warp to map {secondMap} failed: {graph.LastWarpMessage}"); yield break; }
            var after2 = host.View.Current!;
            if (after2.World.Map != secondMap || !after2.World.PlayerControl)
            { Finish(false, $"after warp 2 expected map {secondMap} with control, got map {after2.World.Map} control={after2.World.PlayerControl}"); yield break; }
            yield return WaitForVisualSettle(host, secondMap);
            Say($"ok   warp 2 -> map {after2.World.Map} ({after2.World.Level}), control={after2.World.PlayerControl}, actors={after2.Actors.Count}: {graph.LastWarpMessage}");
            string secondShot = $"warp-2-map{secondMap}.png";
            yield return Shot(shots, secondShot);
            if (_finished) yield break;
            float[] walked2 = new float[1];
            yield return VerifyLeaderWalk(host, $"warp 2 (map {secondMap})", walked2);
            if (walked2[0] < 0.5f)
            { Finish(false, $"leader did not walk after warp 2 ({walked2[0]:F2} units)"); yield break; }

            // 3. Try a refused room (3) and verify refusal text from both pre-check and RequestMapJump.
            string? checkRefusal = game.MapJumpRefusal(RefusedCrashMap, 0);
            if (string.IsNullOrEmpty(checkRefusal) || checkRefusal!.IndexOf("crash", StringComparison.OrdinalIgnoreCase) < 0)
            { Finish(false, $"expected refusal text for room {RefusedCrashMap}, got '{checkRefusal}'"); yield break; }
            bool accepted = game.RequestMapJump(RefusedCrashMap, 0);
            string reqErr = game.LastError;
            if (accepted) { Finish(false, $"RequestMapJump({RefusedCrashMap}, 0) unexpectedly returned true"); yield break; }
            if (string.IsNullOrEmpty(reqErr) || reqErr.IndexOf("crash", StringComparison.OrdinalIgnoreCase) < 0)
            { Finish(false, $"RequestMapJump({RefusedCrashMap}, 0) missing refusal text: '{reqErr}'"); yield break; }
            Say($"ok   refused room {RefusedCrashMap}: check='{checkRefusal}', request='{reqErr}'");

            Finish(true, $"warped {startMap}->{BesaidVillageMap} (bsvr00, walked {walked1[0]:F1}u) -> {secondMap} ({after2.World.Level}, walked {walked2[0]:F1}u) with control and pictures; room {RefusedCrashMap} refused ('{checkRefusal}')");
        }

        private IEnumerator RunMatrix(
            GameHost host,
            DebugLauncher launcher,
            RoomGraphView graph,
            string listArg,
            string? shots,
            double deadline)
        {
            int devSave = GameSettings.Int("devsave", 7);
            var targets = new List<int>();
            foreach (string part in listArg.Split(','))
                if (int.TryParse(part.Trim(), out int m)) targets.Add(m);
            if (targets.Count == 0) { Finish(false, $"empty --room-warp-list: '{listArg}'"); yield break; }

            // Open once so the graph model is loaded for names/regions.
            yield return OpenGraphViaLauncher(launcher, graph);
            if (_finished) yield break;
            graph.Close();
            yield return null;

            int passed = 0, failed = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, $"matrix timed out before target {i + 1}/{targets.Count} (map {targets[i]})"); yield break; }

                int target = targets[i];
                string roomLabel = graph.Model != null && graph.Model.RoomsByMap.TryGetValue(target, out var node)
                    ? $"{node.DisplayName} ({node.EventName}, {RoomGraphRegions.ByRegionId(node.RegionId).Name})"
                    : $"Map {target}";

                // Ensure clean starting state from the requested devsave before each hop so every room is tested independently.
                if (i > 0)
                {
                    host.Game!.RequestDevSave(devSave);
                    double waitLoad = Time.realtimeSinceStartupAsDouble;
                    while (Time.realtimeSinceStartupAsDouble - waitLoad < 1.2) yield return null;
                    yield return WaitForField(deadline);
                    if (_finished) yield break;
                }

                // Wait up to 4 s for native gate to clear (fade finished).
                double gateWait = Time.realtimeSinceStartupAsDouble;
                while (host.Game!.MapJumpRefusal(target, 0) != null && Time.realtimeSinceStartupAsDouble - gateWait < 4.0)
                    yield return null;

                string? refusal = host.Game!.MapJumpRefusal(target, 0);
                if (refusal != null)
                {
                    failed++;
                    Say($"MATRIX [{i + 1}/{targets.Count}] devsave={devSave} -> map {target} {roomLabel}: REFUSED ({refusal})");
                    continue;
                }

                graph.Show(host);
                yield return null;
                graph.SelectRoom(target);
                yield return null;
                int before = graph.WarpFinishedCount;
                if (!graph.TriggerWarpForTest())
                {
                    graph.Close();
                    failed++;
                    Say($"MATRIX [{i + 1}/{targets.Count}] devsave={devSave} -> map {target} {roomLabel}: BUTTON_DISABLED ({graph.WarpReasonLabel?.text})");
                    continue;
                }

                uint u0 = host.View.Current?.Update ?? 0;
                double w0 = Time.realtimeSinceStartupAsDouble;
                while (graph.WarpFinishedCount == before && Time.realtimeSinceStartupAsDouble - w0 < 18.0)
                    yield return null;

                var s = host.View.Current;
                uint uDelta = s != null && s.Update >= u0 ? s.Update - u0 : 0;
                int reachedMap = s?.World.Map ?? -1;
                bool ctrl = s?.World.PlayerControl ?? false;
                bool btl = s?.World.Battle ?? false;
                bool mc = s?.World.MapChange ?? false;
                bool sl = s?.World.SceneLoading ?? false;
                int actors = s?.Actors.Count ?? 0;
                int msgs = s?.Messages.Count ?? 0;
                string lvl = s?.World.Level ?? "";
                int story = s?.World.Story ?? -1;
                double mixLevel = 0.0;
                try { mixLevel = host.Game!.AudioMixLevel(); } catch (Exception) { }

                if (graph.LastWarpOk)
                {
                    passed++;
                    yield return WaitForVisualSettle(host, target);
                    if (shots != null) yield return Shot(shots, $"matrix-s{devSave}-{i + 1:D2}-m{target}.png");
                    Say($"MATRIX [{i + 1}/{targets.Count}] devsave={devSave} -> map {target} {roomLabel}: OK reached={reachedMap} level={lvl} control={ctrl} actors={actors} msgs={msgs} battle={btl} story={story} updates=+{uDelta} audioMix={mixLevel:F3} ({graph.LastWarpMessage})");
                }
                else
                {
                    failed++;
                    Say($"MATRIX [{i + 1}/{targets.Count}] devsave={devSave} -> map {target} {roomLabel}: STALLED/FAIL reached={reachedMap} level={lvl} control={ctrl} actors={actors} msgs={msgs} battle={btl} mapChange={mc} sceneLoading={sl} story={story} updates=+{uDelta} audioMix={mixLevel:F3} ({graph.LastWarpMessage})");
                }
            }

            Finish(true, $"matrix devsave={devSave}: {passed}/{targets.Count} OK, {failed} failed/stalled");
        }

        /// <summary>One live refusal: what the card and the request say now, and that the room stays.</summary>
        private IEnumerator TryRefused(GameHost host, RoomGraphView graph, string state, string expect, List<string> lines, string? shots)
        {
            var game = host.Game!;
            int map = host.View.Current?.World.Map ?? -1;
            // the card's check asks the native gate; give it a few updates to read the state
            string? check = game.MapJumpRefusal(BesaidVillageMap, 0);
            double began = Time.realtimeSinceStartupAsDouble;
            while (check == FFXU.Interop.FfxGame.MapJumpChecking && Time.realtimeSinceStartupAsDouble - began < StepLimit)
            {
                yield return null;
                check = game.MapJumpRefusal(BesaidVillageMap, 0);
            }
            bool queued = game.RequestMapJump(BesaidVillageMap, 0);
            string error = queued ? "" : game.LastError;
            string? result = null;
            if (queued)
            {
                // the boundary job reads the gate again before it jumps: wait for its answer
                began = Time.realtimeSinceStartupAsDouble;
                while (result == null && Time.realtimeSinceStartupAsDouble - began < StepLimit)
                {
                    yield return null;
                    foreach (string r in game.RequestResults()) result = r;
                }
            }
            for (int i = 0; i < 20; i++) yield return null;
            int after = host.View.Current?.World.Map ?? -1;
            var w = host.View.Current?.World;
            string line = $"{state}: map {map}, control={w?.PlayerControl}, battle={w?.Battle}, messages={host.View.Current?.Messages.Count}; "
                + $"check='{check}', request={(queued ? "queued" : "refused")} '{error}'{(result != null ? $", job '{result}'" : "")}, map after {after}";
            lines.Add(line);
            Say($"REFUSAL {line}");
            if (shots != null) yield return Shot(shots, $"refusal-{state.Replace(' ', '-')}.png");
            bool refused = !string.IsNullOrEmpty(check) && check != FFXU.Interop.FfxGame.MapJumpChecking
                && check.IndexOf(expect, StringComparison.OrdinalIgnoreCase) >= 0
                && (!queued || result != null && result.StartsWith("err ", StringComparison.Ordinal));
            if (!refused || after == BesaidVillageMap) Finish(false, $"the {state} did not refuse a warp: {line}");
        }

        private IEnumerator RunRefusals(GameHost host, DebugLauncher launcher, RoomGraphView graph, string? shots, double deadline)
        {
            var lines = new List<string>();
            var game = host.Game!;

            // 1. The field menu (V, the game's triangle) open on the beach.
            yield return Tap(Key.V);
            double began = Time.realtimeSinceStartupAsDouble;
            while (game.MapJumpRefusal(BesaidVillageMap, 0) is not { } why || !why.Contains("field menu"))
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) break;
                yield return null;
            }
            yield return TryRefused(host, graph, "field menu", "field menu", lines, shots);
            if (_finished) yield break;
            for (int i = 0; i < 4 && game.MapJumpRefusal(BesaidVillageMap, 0) is { } m && m.Contains("field menu"); i++)
            {
                yield return Tap(Key.X);
                for (int f = 0; f < 20; f++) yield return null;
            }
            yield return WaitForField(deadline, 70);
            if (_finished) yield break;

            // 2. Kilika port's arrival scene: warp there, then try while its dialog windows are open.
            yield return OpenGraphViaLauncher(launcher, graph);
            if (_finished) yield break;
            graph.SelectRoom(139);
            yield return WaitForWarpButton(graph);
            if (!graph.TriggerWarpForTest()) { Finish(false, $"warp to Kilika port refused from the beach: {graph.WarpReasonLabel?.text}"); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            // past the place-name banners of the fade-in (open at once on arrival): wait for them to go, then for the
            // next open window (state 2) of the arrival scene: a talk box
            bool dialog = false, bannersGone = false;
            string seen = "";
            while (Time.realtimeSinceStartupAsDouble - began < 40.0)
            {
                var s = host.View.Current;
                if (s != null && s.World.Map == 139 && !s.World.MapChange)
                {
                    var shown = new List<string>();
                    bool open = false;
                    foreach (var msg in s.Messages)
                    {
                        shown.Add($"w{msg.Window}:s{msg.State}:m{msg.Mode:x}");
                        open |= msg.State == 2;
                    }
                    string now = string.Join(",", shown);
                    if (now != seen) { seen = now; Say($"kilika messages [{now}] update {s.Update}"); }
                    if (s.Messages.Count == 0) bannersGone = true;
                    else if (bannersGone && open) { dialog = true; break; }
                }
                yield return null;
            }
            if (!dialog) { Finish(false, $"Kilika port's arrival scene showed no talk box after its banners within 40 s (last [{seen}])"); yield break; }
            for (int f = 0; f < 10; f++) yield return null;
            yield return TryRefused(host, graph, "dialog", "", lines, shots);
            if (_finished) yield break;

            // 3. A battle (from a fresh developer save: Kilika's scene holds the game).
            game.RequestDevSave(GameSettings.Int("devsave", 7));
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 1.2;) yield return null;
            yield return WaitForField(deadline, 70);
            if (_finished) yield break;
            var parts = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
            if (parts.Length != 3 || !game.RequestBattle(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2])))
            { Finish(false, $"the battle was refused: {game.LastError}"); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            while (host.View.Current is not { World: { Battle: true } })
            {
                if (Time.realtimeSinceStartupAsDouble - began > 30.0) { Finish(false, "no battle within 30 s"); yield break; }
                yield return null;
            }
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 3.0;) yield return null;
            yield return TryRefused(host, graph, "battle", "battle", lines, shots);
            if (_finished) yield break;

            Finish(true, $"{lines.Count} live refusals: " + string.Join(" | ", lines));
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log($"ffx selftest room-warp PASS: {detail}");
            else Debug.LogError($"ffx selftest room-warp FAIL: {detail}");
#if !UNITY_EDITOR
            Application.Quit(pass ? 0 : 1);
#endif
        }
    }
}
