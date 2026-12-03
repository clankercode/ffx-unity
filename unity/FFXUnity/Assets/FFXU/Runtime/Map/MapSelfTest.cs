#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// The map's player checks. <c>--map-shots=DIR</c> takes the pictures (the minimap, the opening as frames, the
    /// room map, an orbited view) and checks that the game is held while the room map is open and runs after.
    /// <c>--map-bench=FILE</c> measures what the map costs on the GPU and the main thread. Both end the player.
    /// <c>--map-jump=MAP,ENTRANCE</c> moves to another room first (decimal or 0x numbers).
    /// </summary>
    internal sealed class MapSelfTest : MonoBehaviour
    {
        private static readonly float[] OpeningSteps = { 0, .14f, .28f, .42f, .56f, .7f, .85f, 1 };
        private string? _shots, _bench;
        private bool _started;

        private void Awake()
        {
            _shots = GameSettings.Arg("map-shots");
            _bench = GameSettings.Arg("map-bench");
        }

        private void Update()
        {
            if (_started || MapView.Instance == null || GameHost.Instance is not { Started: true }) return;
            _started = true;
            StartCoroutine(Run(MapView.Instance, GameHost.Instance));
        }

        private IEnumerator Run(MapView map, GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            // the developer save, then the room and the player's control
            while (!Late() && (host.View.Current is not { } s || !s.World.PlayerControl || !s.World.Level.StartsWith("/map/", StringComparison.Ordinal))) yield return null;
            if (GameSettings.Arg("map-jump") is { } jump && !Late())
            {
                var parts = jump.Split(',');
                if (parts.Length != 2 || !Number(parts[0], out int target) || !Number(parts[1], out int entrance)) { Finish(false, "--map-jump takes MAP,ENTRANCE"); yield break; }
                if (!host.Game!.RequestMapJump(target, entrance)) { Finish(false, $"the game refused the jump to map 0x{target:x}: {host.Game.LastError}"); yield break; }
                while (!Late() && host.View.Current?.World.Map != target) yield return null;
                while (!Late() && host.View.Current is { } s && (!s.World.PlayerControl || s.World.MapChange)) yield return null;
            }
            while (!Late() && !map.Showing) yield return null;
            if (Late())
            {
                var w = host.View.Current?.World;
                Finish(false, $"the minimap never showed: level {w?.Level}, map 0x{w?.Map:x}, control {w?.PlayerControl}, room ready {map.RoomReady}, shown level {StateView3D.Instance?.MapLevel}");
                yield break;
            }
            // the room's people and props load a moment after the room
            double settle = Time.realtimeSinceStartupAsDouble + (double.TryParse(GameSettings.Arg("map-settle"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : 4);
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            if (_bench != null) yield return Bench(map, host, _bench);
            else yield return Shots(map, host, _shots!);
        }

        private static bool Number(string text, out int value) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        // ---- pictures ----------------------------------------------------------------------------------------------

        private IEnumerator Shots(MapView map, GameHost host, string dir)
        {
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            yield return Shot(dir, "minimap");
            string minimap = map.Summary;
            long before = host.View.Current!.Update;
            for (int i = 0; i < OpeningSteps.Length; i++)
            {
                map.ForcedProgress = OpeningSteps[i];
                for (int k = 0; k < 3; k++) yield return null;
                yield return Shot(dir, $"open-{i}");
            }
            // open: the game must hold
            for (float t = 0; t < .8f; t += Time.unscaledDeltaTime) yield return null;
            long held = host.View.Current!.Update;
            bool paused = host.Game!.IsPaused, claimed = map.HoldsPause;
            for (float t = 0; t < 1.2f; t += Time.unscaledDeltaTime) yield return null;
            long still = host.View.Current!.Update;
            yield return Shot(dir, "room");
            map.Orbit(140, 36, .55f);
            for (int k = 0; k < 4; k++) yield return null;
            yield return Shot(dir, "room-orbit");
            map.Orbit(-50, 74, 1);
            for (int k = 0; k < 4; k++) yield return null;
            yield return Shot(dir, "room-above");
            // closed: the game must run again
            map.ForcedProgress = null;
            map.State.Close();
            // the closing takes a third of a second of the map's own clock, which a slow software renderer stretches:
            // count frames, not seconds (it must be shut within 120 frames), then give the game time to move
            int frames = 0;
            while (map.State.Active && frames++ < 120) yield return null;
            bool shut = !map.State.Active;
            double until = Time.realtimeSinceStartupAsDouble + 6;
            while (host.View.Current!.Update <= still && Time.realtimeSinceStartupAsDouble < until) yield return null;
            for (int k = 0; k < 3; k++) yield return null;
            long after = host.View.Current!.Update;
            bool ok = paused && claimed && still == held && after > still && !host.Game.IsPaused && shut;
            Finish(ok, $"{minimap}; opened at update {before}, turned {map.Turned:F0} deg; held {held} -> {still} (parked {paused}, the map's own pause {claimed}); "
                + $"shut {shut} after {frames} frame(s) and ran on to {after} (parked {host.Game.IsPaused})");
        }

        private static IEnumerator Shot(string dir, string name)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(texture.GetPixels32());
            rgb.Apply();
            string file = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Destroy(texture); Destroy(rgb);
            Debug.Log($"ffx map: picture {file}");
        }

        // ---- cost --------------------------------------------------------------------------------------------------

        private IEnumerator Bench(MapView map, GameHost host, string file)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var report = new StringBuilder("{\n");
            report.Append($"  \"gpu\": \"{SystemInfo.graphicsDeviceName}\", \"api\": \"{SystemInfo.graphicsDeviceType}\", \"width\": {Screen.width}, \"height\": {Screen.height},\n");
            report.Append($"  \"room\": \"{map.Summary}\",\n  \"phases\": [\n");
            float seconds = GameSettings.Int("map-bench-seconds", 6);
            // each phase next to its own baseline: the same world, with and without the map
            (string Name, bool Off, float? Progress, bool Redraw, bool Moving)[] phases =
            {
                ("running, no map", true, null, false, false), ("minimap, standing", false, 0f, false, false), ("minimap, walking", false, 0f, false, true),
                ("minimap, room redrawn every frame", false, 0f, true, true),
                ("running, no map (again)", true, null, false, false),
                ("room map", false, 1f, false, false), ("room map, room redrawn every frame", false, 1f, true, true),
                ("held, no map", true, null, false, false)
            };
            double[] gpuMs = new double[phases.Length], frameMs = new double[phases.Length];
            double perTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            for (int p = 0; p < phases.Length; p++)
            {
                var phase = phases[p];
                bool heldBaseline = phase.Name.StartsWith("held", StringComparison.Ordinal);
                map.ForceOff = phase.Off; map.ForcedProgress = phase.Off ? null : phase.Progress; map.AlwaysRedraw = phase.Redraw; map.Moving = phase.Moving;
                // the map lets go of its own pause a frame after it shuts: hold the baseline only after that
                for (float t = 0; t < .4f; t += Time.unscaledDeltaTime) yield return null;
                if (heldBaseline) host.Game!.SetPaused(true);
                for (float t = 0; t < 1.1f; t += Time.unscaledDeltaTime) yield return null;
                map.Measure = true; map.Cost = default; map.Parts = default;
                double sum = 0; int n = 0, frames = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return null;
                    frames++;
                    if (gpu.Valid && gpu.LastValue > 0) { sum += gpu.LastValue * 1e-6; n++; }
                }
                double elapsed = Time.realtimeSinceStartupAsDouble - start;
                map.Measure = false;
                if (heldBaseline) host.Game!.SetPaused(false);
                var cost = map.Cost;
                var parts = map.Parts;
                int ticks = Mathf.Max(cost.Frames, 1);
                gpuMs[p] = n > 0 ? sum / n : -1; frameMs[p] = elapsed / frames * 1000;
                double cpu = cost.Frames > 0 ? cost.Ticks * perTick / cost.Frames : 0, bytes = cost.Frames > 0 ? (double)cost.Bytes / cost.Frames : 0;
                report.Append(string.Format(CultureInfo.InvariantCulture,
                    "    {{\"phase\": \"{0}\", \"gpu_ms\": {1:F4}, \"frame_ms\": {2:F4}, \"frames\": {3}, \"map_main_thread_ms\": {4:F4}, \"map_bytes_per_frame\": {5:F1}, "
                    + "\"room_ms\": {6:F4}, \"markers_ms\": {7:F4}, \"picture_ms\": {8:F4}, \"rooms_drawn\": {9}, \"pictures_drawn\": {10} }}{11}\n",
                    phase.Name, gpuMs[p], frameMs[p], frames, cpu, bytes, parts.Room * perTick / ticks, parts.Mark * perTick / ticks, parts.Picture * perTick / ticks,
                    parts.Rooms, parts.Pictures, p + 1 < phases.Length ? "," : ""));
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx map bench: {0}: GPU {1:F3} ms, frame {2:F3} ms, map main thread {3:F4} ms (room {5:F4}, markers {6:F4}, picture {7:F4}; {8} room and {9} picture draw(s) in {10} frames), {4:F1} B/frame",
                    phase.Name, gpuMs[p], frameMs[p], cpu, bytes, parts.Room * perTick / ticks, parts.Mark * perTick / ticks, parts.Picture * perTick / ticks, parts.Rooms, parts.Pictures, cost.Frames));
            }
            map.Moving = false;
            gpu.Dispose();
            report.Append("  ],\n");
            double running = (gpuMs[0] + gpuMs[4]) / 2;
            report.Append(string.Format(CultureInfo.InvariantCulture,
                "  \"minimap_gpu_ms\": {0:F4}, \"minimap_walking_gpu_ms\": {1:F4}, \"minimap_redraw_gpu_ms\": {2:F4}, \"room_map_gpu_ms\": {3:F4}, \"room_map_redraw_gpu_ms\": {4:F4}\n}}\n",
                gpuMs[1] - running, gpuMs[2] - running, gpuMs[3] - running, gpuMs[5] - gpuMs[7], gpuMs[6] - gpuMs[7]));
            file = Path.GetFullPath(file);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, report.ToString());
            bool real = gpuMs[0] > 0 && SystemInfo.graphicsDeviceName.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) < 0;
            Finish(real, $"cost written to {file} ({SystemInfo.graphicsDeviceName})");
        }

        private void Finish(bool pass, string why)
        {
            Debug.Log($"ffx map: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
