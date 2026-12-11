#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.RoomMap;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// <c>--selftest-dream</c>: the flashback filter's player check. Reach a dream with <c>--loadpack</c> or
    /// <c>--devsave</c>, optionally <c>--dream-walk=X,Z</c> (walk to the story's marker, field units) and
    /// <c>--dream-face=X,Z</c> (examine the object there), then the check confirms the game's messages until the game
    /// draws its dream (phase 5), and fails when:
    /// <list type="bullet">
    /// <item>the game is stuck (no new update for 5 s), or the time runs out (<c>--selftest-timeout</c>, 240 s);</item>
    /// <item>the dream phase is 5 on a dream map but no dream layer is drawn (as the capture sees it) within 5 s;</item>
    /// <item>the dream phase is 5 and the game drew its layers, but FFXU draws no dream layer within 5 s, or the
    /// picture does not change with it;</item>
    /// <item>the game's grain, sepia and vignette are not all among the quads it drew;</item>
    /// <item>the filter stops while the game is held (paused).</item>
    /// </list>
    /// <c>--dream-shots=DIR</c> writes the pictures (each look, without the filter, and held);
    /// <c>--dream-bench=FILE</c> measures each look's GPU time against none with the game held.
    /// </summary>
    internal sealed class DreamSelfTest : MonoBehaviour
    {
        private const double StuckSeconds = 5;
        private ScreenPassesRuntime _runtime = null!;
        private string? _shots, _bench;
        private bool _done;

        internal static void Install(ScreenPassesRuntime runtime)
        {
            if (!GameSettings.Flag("selftest-dream")) return;
            var test = runtime.gameObject.AddComponent<DreamSelfTest>();
            test._runtime = runtime;
        }

        private void Start()
        {
            _shots = GameSettings.Arg("dream-shots");
            _bench = GameSettings.Arg("dream-bench");
            if (_shots != null) Directory.CreateDirectory(_shots);
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.View.Current == null)) yield return null;
            var host = GameHost.Instance!;
            if (Late()) { Finish(false, "the game never started"); yield break; }
            // stuck: no new update for StuckSeconds (the game held without asking, or a crash in the core)
            uint lastUpdate = 0; double changed = Time.realtimeSinceStartupAsDouble;
            bool Stuck()
            {
                uint u = host.View.Current?.Update ?? 0;
                double now = Time.realtimeSinceStartupAsDouble;
                if (u != lastUpdate) { lastUpdate = u; changed = now; return false; }
                return now - changed > StuckSeconds && !host.Game!.IsPaused;
            }
            if (GameSettings.Arg("dream-walk") is { } walk)
            {
                if (!Point(walk, out var goal) || !Point(GameSettings.Arg("dream-face") ?? walk, out var face)) { Finish(false, "--dream-walk and --dream-face take X,Z (the game's field units)"); yield break; }
                // the room first, with the player's control (a developer save or a pack lands there)
                while (!Late() && host.View.Current is { } s0 && (!s0.World.PlayerControl || s0.World.MapChange || PlayerAt(host) == null))
                {
                    if (Stuck()) { Finish(false, $"stuck before the walk at update {lastUpdate}, map {s0.World.Map}"); yield break; }
                    yield return null;
                }
                string? error = null;
                yield return Walk(host, goal, face, Late, Stuck, e => error = e);
                if (error != null) { Finish(false, error); yield break; }
            }
            // until the game draws its dream: confirm what it asks (the flashback's messages)
            double tapped = 0, report = 0, phase5 = 0;
            host.Capture(this, true);
            while (!_runtime.Dream.Drawn)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var s = host.View.Current;
                // phase 5 is the game drawing its dream: no layer drawn within 5 s of it is a failure, not a wait
                if (_runtime.Dream.Phase != 5 || !DreamFilter.IsDreamMap(_runtime.Dream.Map)) phase5 = 0;
                else if (phase5 == 0) phase5 = now;
                else if (now - phase5 > StuckSeconds) { Finish(false, $"the dream phase is 5 but no dream layer was drawn in {StuckSeconds} s: map {_runtime.Dream.Map}, fade {_runtime.Dream.Fade:F2}, calls {_runtime.Dream.Calls}, quads {_runtime.Dream.Quads.Count}"); yield break; }
                if (Late()) { Finish(false, $"no dream drawn in time: map {s?.World.Map}, dream on {_runtime.Dream.On}, phase {_runtime.Dream.Phase}, fade {_runtime.Dream.Fade:F2}, calls {_runtime.Dream.Calls}"); yield break; }
                if (Stuck()) { Finish(false, $"stuck at update {lastUpdate} (map {s?.World.Map}) waiting for the dream (on {_runtime.Dream.On}, phase {_runtime.Dream.Phase})"); yield break; }
                if (s != null && !s.World.PlayerControl && now - tapped > .7) { host.TapUpdates(0x1c, 2); tapped = now; }
                if (now - report > 5) { report = now; Debug.Log($"ffxu dream check: waiting: update {s?.Update}, map {s?.World.Map}, control {s?.World.PlayerControl}, dream on {_runtime.Dream.On}, phase {_runtime.Dream.Phase}"); }
                yield return null;
            }
            host.Capture(this, false);
            var d = _runtime.Dream;
            Debug.Log($"ffxu dream check: the game draws its dream at update {d.Update} on map {d.Map}: phase {d.Phase}, fade {d.Fade:F3}, {d.Quads.Count} quad(s): {Describe(d)}");
            if (d.Phase != 5) { Finish(false, $"the game drew the dream at phase {d.Phase}, not 5"); yield break; }
            bool grain = false, sepia = false, vignette = false;
            foreach (var q in d.Quads)
            {
                grain |= q.Texture == DreamFilter.Texture.Noise;
                vignette |= q.Texture == DreamFilter.Texture.Vignette;
                sepia |= q.Texture == DreamFilter.Texture.None && q.Colour.r == 0xba && q.Colour.g == 0x9e && q.Colour.b == 0x55;
            }
            if (!grain || !sepia || !vignette) { Finish(false, $"the game's layers are not all there: grain {grain}, sepia {sepia}, vignette {vignette}"); yield break; }
            // FFXU draws a dream layer within 5 s (the classic look reads the game's textures first)
            var report2 = new StringBuilder();
            foreach (bool classic in new[] { true, false })
            {
                _runtime.ForcedClassic = classic;
                int before = _runtime.FramesDrawn;
                double until = Time.realtimeSinceStartupAsDouble + StuckSeconds;
                while (_runtime.FramesDrawn < before + 3 && Time.realtimeSinceStartupAsDouble < until) yield return null;
                if (_runtime.FramesDrawn < before + 3)
                {
                    Finish(false, $"phase 5 and the game drew its layers, but FFXU drew no dream layer in {StuckSeconds} s under the {(classic ? "Classic" : "Remastered")} look (textures ready {_runtime.TexturesReady})");
                    yield break;
                }
            }
            // the pictures at the filter's full strength: the game fades it in (the fade falls from 1 to 0) over the
            // flashback's first seconds; at most 20 s, then as it is
            double full = Time.realtimeSinceStartupAsDouble + 20;
            while (_runtime.Dream.Fade > 0.02f && Time.realtimeSinceStartupAsDouble < full)
            {
                if (Stuck()) { Finish(false, $"stuck at update {lastUpdate} while the filter faded in"); yield break; }
                if (!_runtime.Dream.Drawn && Time.realtimeSinceStartupAsDouble > full - 15) break;
                yield return null;
            }
            Debug.Log($"ffxu dream check: pictures at update {_runtime.Dream.Update}, fade {_runtime.Dream.Fade:F3}, {_runtime.Dream.Quads.Count} quad(s): {Describe(_runtime.Dream)}");
            // the pictures: each look against none, the same frame (the game held)
            host.Game!.SetPaused(true);
            for (int i = 0; i < 4; i++) yield return null;
            Color32 meanOff = default, meanClassic = default, meanRemastered = default;
            _runtime.Suppressed = true;
            yield return Shot("off", c => meanOff = c);
            _runtime.Suppressed = false;
            _runtime.ForcedClassic = true;
            yield return Shot("classic", c => meanClassic = c);
            _runtime.ForcedClassic = false;
            yield return Shot("remastered", c => meanRemastered = c);
            report2.Append($"means off {Fmt(meanOff)}, classic {Fmt(meanClassic)}, remastered {Fmt(meanRemastered)}");
            int Warmth(Color32 c) => c.r - c.b;
            bool changes = Differs(meanOff, meanClassic) && Differs(meanOff, meanRemastered);
            bool warmer = Warmth(meanClassic) > Warmth(meanOff) && Warmth(meanRemastered) > Warmth(meanOff);
            // held: the filter stays (the game, paused, redraws its saved records; FFXU keeps the last update's)
            int held = _runtime.FramesDrawn;
            for (int i = 0; i < 10; i++) yield return null;
            bool holds = _runtime.FramesDrawn >= held + 8;
            if (_bench != null) yield return Bench(host);
            host.Game.SetPaused(false);
            _runtime.ForcedClassic = null;
            if (!changes) { Finish(false, $"the filter does not change the picture ({report2})"); yield break; }
            if (!warmer) { Finish(false, $"the filter does not warm the picture ({report2})"); yield break; }
            if (!holds) { Finish(false, $"the filter stopped while the game was held ({_runtime.FramesDrawn - held} of 10 frames)"); yield break; }
            Finish(true, $"dream at update {d.Update} map {d.Map}, {d.Quads.Count} quads, game drew it in {_runtime.UpdatesDrawn} update(s); {report2}; held {_runtime.FramesDrawn - held}/10 frames");
        }

        private static string Describe(DreamFilter d)
        {
            var b = new StringBuilder();
            foreach (var q in d.Quads)
                b.Append(string.Format(CultureInfo.InvariantCulture, "[{0} {1:F0},{2:F0}-{3:F0},{4:F0} rgba {5:x2}{6:x2}{7:x2}{8:x2}] ", q.Texture, q.Rect.xMin, q.Rect.yMin, q.Rect.xMax, q.Rect.yMax, q.Colour.r, q.Colour.g, q.Colour.b, q.Colour.a));
            return b.ToString();
        }

        private static string Fmt(Color32 c) => $"{c.r}/{c.g}/{c.b}";
        private static bool Differs(Color32 a, Color32 b) => Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) >= 6;

        private IEnumerator Shot(string name, Action<Color32> mean)
        {
            // two frames for the switch to reach the picture
            yield return null; yield return null;
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var px = texture.GetPixels32();
            long r = 0, g = 0, b = 0;
            // the middle 80%: a corner or a border of FFXU's interface is not the picture
            int w = texture.width, h = texture.height, n = 0;
            for (int y = h / 10; y < h * 9 / 10; y += 2)
                for (int x = w / 10; x < w * 9 / 10; x += 2) { var c = px[y * w + x]; r += c.r; g += c.g; b += c.b; n++; }
            mean(n > 0 ? new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255) : default);
            if (_shots != null)
            {
                var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
                rgb.SetPixels32(px); rgb.Apply();
                string file = Path.Combine(_shots, "dream-" + name + ".png");
                File.WriteAllBytes(file, rgb.EncodeToPNG());
                Destroy(rgb);
                Debug.Log($"ffxu dream check: picture {file}");
            }
            Destroy(texture);
        }

        private IEnumerator Bench(GameHost host)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            float seconds = GameSettings.Int("dream-bench-seconds", 5);
            (string Name, bool Off, bool Classic)[] phases = { ("none", true, true), ("classic", false, true), ("remastered", false, false), ("none again", true, true) };
            var gpuMs = new double[phases.Length];
            var frameMs = new double[phases.Length];
            var report = new StringBuilder("{\n");
            report.Append($"  \"gpu\": \"{SystemInfo.graphicsDeviceName}\", \"api\": \"{SystemInfo.graphicsDeviceType}\", \"width\": {Screen.width}, \"height\": {Screen.height},\n  \"phases\": [\n");
            for (int p = 0; p < phases.Length; p++)
            {
                _runtime.Suppressed = phases[p].Off; _runtime.ForcedClassic = phases[p].Classic;
                for (float t = 0; t < 1f; t += Time.unscaledDeltaTime) yield return null;
                double sum = 0; int n = 0, frames = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return null;
                    frames++;
                    if (gpu.Valid && gpu.LastValue > 0) { sum += gpu.LastValue * 1e-6; n++; }
                }
                gpuMs[p] = n > 0 ? sum / n : -1;
                frameMs[p] = (Time.realtimeSinceStartupAsDouble - start) / Math.Max(frames, 1) * 1000;
                report.Append(string.Format(CultureInfo.InvariantCulture, "    {{\"phase\": \"{0}\", \"gpu_ms\": {1:F4}, \"frame_ms\": {2:F4}, \"fps\": {3:F1}, \"frames\": {4}}}{5}\n",
                    phases[p].Name, gpuMs[p], frameMs[p], 1000 / Math.Max(frameMs[p], 1e-6), frames, p + 1 < phases.Length ? "," : ""));
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffxu dream bench: {0}: GPU {1:F3} ms, frame {2:F3} ms ({3:F0} fps)", phases[p].Name, gpuMs[p], frameMs[p], 1000 / Math.Max(frameMs[p], 1e-6)));
            }
            gpu.Dispose();
            _runtime.Suppressed = false;
            double none = (gpuMs[0] + gpuMs[3]) / 2;
            report.Append(string.Format(CultureInfo.InvariantCulture, "  ],\n  \"classic_gpu_ms\": {0:F4}, \"remastered_gpu_ms\": {1:F4}\n}}\n", gpuMs[1] - none, gpuMs[2] - none));
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffxu dream bench: pass cost classic {0:F3} ms, remastered {1:F3} ms (GPU, against none {2:F3} ms)", gpuMs[1] - none, gpuMs[2] - none, none));
            string file = Path.GetFullPath(_bench!);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, report.ToString());
        }

        // ---- walking to the story's marker and examining it (the flashback starts from the game's own event) ----

        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly bool[] _arrows = new bool[4];
        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);
        /// <summary>How near the examined object the player must stand (ff33 measured the pit's examine at about 8).</summary>
        private const float Reach = 8.2f;

        private static Vector3? PlayerAt(GameHost host)
        {
            foreach (var actor in host.View.Actors())
                if (actor.Actor.Player) return actor.Root.Origin;
            return null;
        }

        /// <summary>X,Z in the game's field units, as a point on the ground in Unity space.</summary>
        private static bool Point(string text, out Vector3 at)
        {
            at = default;
            var parts = text.Split(',');
            if (parts.Length != 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)) return false;
            at = MapData.World(x, 0, z);
            return true;
        }

        /// <summary>
        /// Walks the player over the walk mesh to <paramref name="goal"/> (or as near as the floor lets), turns to
        /// <paramref name="face"/> and confirms, until the game takes the control (its event starts). Ends in 5 s
        /// when the player stops getting nearer; an error when the event never starts.
        /// </summary>
        private IEnumerator Walk(GameHost host, Vector3 goal, Vector3 face, Func<bool> late, Func<bool> stuck, Action<string> fail)
        {
            var here = host.View.Current!;
            var at = PlayerAt(host)!.Value;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(here.World.Level), here.World.Map);
            var way = data?.Walk != null ? MapRoute.Find(data.Walk, at, goal) : new List<Vector3>();
            if (way.Count == 0) way.Add(goal);
            var steps = new StringBuilder();
            foreach (var w in way) steps.Append(string.Format(CultureInfo.InvariantCulture, " ({0:F0},{1:F0})", w.x, w.z));
            Debug.Log($"ffxu dream check: walking {way.Count} step(s) from {at:F1} to {goal:F1} in {here.World.Level} (map {here.World.Map}), then examining towards {face:F1}; steps{steps}");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double nearer = Time.realtimeSinceStartupAsDouble, tapped = 0, told = 0;
            int flips = 0, tries = 0;
            bool arrived = false, straight = false;
            try
            {
                while (true)
                {
                    if (late()) { fail("timed out walking to the marker"); yield break; }
                    if (stuck()) { fail($"stuck at update {host.View.Current?.Update} while walking"); yield break; }
                    var s = host.View.Current!;
                    double now = Time.realtimeSinceStartupAsDouble;
                    // the game took the control: its event runs (the examine worked)
                    if (arrived && !s.World.PlayerControl) { Debug.Log($"ffxu dream check: the event started after {tries} confirm(s) at update {s.Update}"); yield break; }
                    if (!s.World.PlayerControl || PlayerAt(host) is not { } p) { Steer(Vector3.zero, side); yield return null; continue; }
                    if (!arrived)
                    {
                        int near = 0;
                        float nearest = float.MaxValue;
                        for (int i = 0; i < way.Count; i++)
                        {
                            float d = Flat(way[i] - p).sqrMagnitude;
                            if (d < nearest) { nearest = d; near = i; }
                        }
                        int aim = Mathf.Min(near + 1, way.Count - 1);
                        while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 1) aim++;
                        // the last leg: straight at the marker (the walk mesh's last open triangle may be beside it)
                        if (straight) aim = way.Count - 1;
                        var towards = Flat((straight ? goal : way[aim]) - p);
                        float left = towards.magnitude + (way.Count - 1 - aim) * 1000f;
                        if (now - told > 2) { told = now; Debug.Log($"ffxu dream check: at {p:F1}, step {aim} of {way.Count}, {Flat(goal - p).magnitude:F1} from the marker"); }
                        if (Flat(goal - p).magnitude < .6f) arrived = true;
                        else if (left < best - .2f) { best = left; nearer = now; flips = 0; }
                        else if (now - nearer > 2.5)
                        {
                            // no nearer: the floor ends here (the fire pit's mound), or the camera's sides are mirrored
                            float fromMarker = Flat(goal - p).magnitude;
                            if (fromMarker < 4 || straight && Flat(face - p).magnitude < 9) arrived = true;
                            else if (aim == way.Count - 1 && !straight) { straight = true; best = float.MaxValue; nearer = now; Debug.Log($"ffxu dream check: straight at the marker from {p:F1}"); }
                            else if (++flips > 3) { fail($"the player is stuck at {p:F1}, {fromMarker:F1} from the marker, {Flat(face - p).magnitude:F1} from the examined object"); yield break; }
                            else { side = -side; best = float.MaxValue; nearer = now; Debug.Log($"ffxu dream check: steering mirrored at {p:F1}"); }
                        }
                        if (arrived) { Steer(Vector3.zero, side); Debug.Log($"ffxu dream check: at {p:F1}, {Flat(goal - p).magnitude:F1} from the marker, {Flat(face - p).magnitude:F1} from the examined object"); }
                        else Steer(towards, side);
                        yield return null;
                        continue;
                    }
                    // drifted far off the spot: walk back to it
                    if (Flat(face - p).magnitude > 15) { arrived = false; straight = true; best = float.MaxValue; nearer = now; continue; }
                    // out of the examine's reach (ff33: within about 8 units of the pit): a short step towards the object
                    if (Flat(face - p).magnitude > Reach && now - tapped > 0.5)
                    {
                        Steer(Flat(face - p), side);
                        for (int i = 0; i < 4; i++) yield return null;
                        Steer(Vector3.zero, side);
                        tapped = Time.realtimeSinceStartupAsDouble - 1.0;
                        continue;
                    }
                    // face the object (a two-frame push turns the player more than it moves them), let go, then confirm
                    // with a human-length hold (ff33: 120 ms taps fired the pit's examine)
                    if (now - tapped > 1.5)
                    {
                        if (++tries > 10) { fail($"examined {tries - 1} times at {p:F1} ({Flat(face - p).magnitude:F1} from the examined object) but the game never took the control"); yield break; }
                        Steer(Flat(face - p), side);
                        for (int i = 0; i < 2; i++) yield return null;
                        Steer(Vector3.zero, side);
                        for (int i = 0; i < 6; i++) yield return null;
                        host.TapUpdates(0x1c, 4);
                        tapped = Time.realtimeSinceStartupAsDouble;
                        Debug.Log($"ffxu dream check: examine {tries} at {PlayerAt(host):F1}");
                    }
                    yield return null;
                }
            }
            finally
            {
                Steer(Vector3.zero, side);
                host.Capture(this, false);
            }
        }

        /// <summary>Holds the arrow keys for a direction on the ground, as the game's camera sees it (zero: lets go).</summary>
        private void Steer(Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(0, ahead > .38f); Hold(1, ahead < -.38f); Hold(2, across < -.38f); Hold(3, across > .38f);
        }

        private void Hold(int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            GameHost.Instance?.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            GameHost.Instance?.Capture(this, false);
            Debug.Log($"ffx selftest dream: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
