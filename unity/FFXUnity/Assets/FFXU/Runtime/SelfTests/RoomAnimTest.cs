// FFXU (lane B19, room-animations): a room's own animations, measured frame by frame on the real game.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using FFXU.Runtime.RoomMap;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-room-anim=DIR --devsave=N</c>: walks to a room, then writes what every drawn frame showed, at
    /// each frame rate asked for, so an animation that stands still or flickers can be read from numbers.
    /// <list type="bullet">
    /// <item><c>--room-anim-walk=17,42/84,146</c>: the rooms to walk through, by map number; a step may name
    /// several (<c>/</c>) when the story picks the event. The walk is the room map check's (lane map,
    /// <c>MapSelfTest.Walk</c>): a way over the walk mesh, the arrow keys held towards it.</item>
    /// <item><c>--room-anim-fps=30,144</c>: the frame rate caps to measure at, one after another (0: uncapped).</item>
    /// <item><c>--room-anim-seconds=5</c>: how long each lasts; <c>--room-anim-shots=6</c>: frames in a row kept
    /// as pictures at the end of each.</item>
    /// <item><c>--room-anim-picture-every=N</c>: read the picture back only every Nth frame (reading every frame
    /// holds the frame rate down; the cells of a frame not read are 0).</item>
    /// </list>
    /// Per frame, in <c>DIR/fps-N.csv</c> (a relative DIR is under the run's data folder): the game's update, the
    /// effect capture shown (its update, draws, vertices and a sum over them), what of it was drawn, and the picture's
    /// mean brightness in a 16 x 9 grid. Fails when Unity refused a mesh upload on the way (an effect capture drawn
    /// with the last capture's vertices).
    /// </summary>
    internal sealed class RoomAnimTest : MonoBehaviour
    {
        private const int Columns = 16, Rows = 9;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly bool[] _arrows = new bool[4];
        private string _dir = "";
        private string? _error;
        private bool _started;
        // Unity's refusals of a mesh upload ("Mesh.vertices is too small..."): an effect capture drawn with the last
        // capture's vertices, which is what made build 011's lamps flicker
        private int _meshWarnings;

        private void OnEnable() => Application.logMessageReceived += OnLog;
        private void OnDisable() => Application.logMessageReceived -= OnLog;
        private void OnLog(string text, string stack, LogType type)
        {
            if (type != LogType.Log && text.StartsWith("Mesh.", StringComparison.Ordinal)) _meshWarnings++;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-room-anim") is not { Length: > 0 } dir || GameHost.Instance == null) return;
            // a relative folder is the run's own data folder's (a box run's files come back from there)
            new GameObject("Room animation check").AddComponent<RoomAnimTest>()._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !Settled(host)) yield return null;
            foreach (var step in (GameSettings.Arg("room-anim-walk") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var targets = new List<int>();
                foreach (var word in step.Split('/'))
                    if (Number(word, out int map)) targets.Add(map);
                if (targets.Count == 0) { Finish(false, $"--room-anim-walk: '{step}' is not a map number"); yield break; }
                if (host.View.Current is { } now && targets.Contains(now.World.Map)) continue;
                yield return Walk(host, targets, Late);
                if (_error != null) { Finish(false, _error); yield break; }
            }
            while (!Late() && (!Settled(host) || StateView3D.Instance?.ModelsPending != 0)) yield return null;
            if (Late()) { Finish(false, $"timed out before the room settled: {Where(host)}"); yield break; }
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            Directory.CreateDirectory(_dir);
            float seconds = GameSettings.Int("room-anim-seconds", 5);
            int shots = Mathf.Clamp(GameSettings.Int("room-anim-shots", 6), 0, 24);
            var summary = new StringBuilder();
            foreach (var word in (GameSettings.Arg("room-anim-fps") ?? "30,144").Split(','))
            {
                if (!int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps)) continue;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps > 0 ? fps : -1;
                for (float t = 0; t < 1.5f; t += Time.unscaledDeltaTime) yield return null;
                yield return Measure(host, fps, seconds, shots, summary);
            }
            Finish(_meshWarnings == 0, $"{Where(host)}:{summary} {_meshWarnings} refused mesh upload(s) since the start");
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && s.World.PlayerControl && !s.World.MapChange
            && s.World.Level.StartsWith("/map/", StringComparison.Ordinal) && StateView3D.Instance?.MapLevel == s.World.Level;

        private static string Where(GameHost host) => host.View.Current is { } s
            ? $"map 0x{s.World.Map:x} {s.World.Level} story {s.World.Story} control {s.World.PlayerControl}" : "no snapshot";

        private static bool Number(string text, out int value) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        // ---- the measurement -----------------------------------------------------------------------------------------

        private IEnumerator Measure(GameHost host, int fps, float seconds, int shots, StringBuilder summary)
        {
            var kept = new List<Texture2D>();
            var cells = new double[Columns * Rows];
            var csv = new StringBuilder("frame,time,dt,update,decoded,alpha,revision,capture_update,capture_draws,capture_vertices,capture_sum,glow_after,shown_draws,shown_textured,pan,shift_x,shift_y");
            for (int i = 0; i < cells.Length; i++) csv.Append(",c").Append(i);
            csv.Append('\n');
            var draw = EffectsRuntime.Instance?.Draw;
            if (draw != null) Describe(draw, fps);
            // a picture read back every frame holds the frame rate down: --room-anim-picture-every=N reads every Nth
            int every = Mathf.Max(GameSettings.Int("room-anim-picture-every", 1), 1);
            int frames = 0, empty = 0, behind = 0, warnings = _meshWarnings;
            double start = Time.realtimeSinceStartupAsDouble;
            long firstUpdate = host.View.Current?.Update ?? 0;
            while (Time.realtimeSinceStartupAsDouble - start < seconds || kept.Count < shots)
            {
                yield return new WaitForEndOfFrame();
                bool keep = Time.realtimeSinceStartupAsDouble - start >= seconds;
                if (keep || frames % every == 0)
                {
                    var picture = ScreenCapture.CaptureScreenshotAsTexture();
                    Brightness(picture, cells);
                    if (keep) kept.Add(picture);
                    else Destroy(picture);
                }
                else Array.Clear(cells, 0, cells.Length);
                var s = host.View.Current;
                var capture = draw?.Capture;
                double sum = 0;
                if (capture != null)
                    for (int i = 0; i < capture.VertexCount; i++)
                        sum += capture.Colours[i].a + capture.Colours[i].r + capture.Positions[i].y * .001;
                if (draw != null && draw.Shown.Draws == 0) empty++;
                if (capture != null && s != null && capture.Update < s.Update) behind++;
                csv.Append(frames).Append(',').Append((Time.realtimeSinceStartupAsDouble - start).ToString("F4", CultureInfo.InvariantCulture))
                    .Append(',').Append(Time.unscaledDeltaTime.ToString("F4", CultureInfo.InvariantCulture))
                    .Append(',').Append(s?.Update ?? 0).Append(',').Append(host.View.Decoded)
                    .Append(',').Append(host.View.Alpha.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(',').Append(draw?.Revision ?? -1).Append(',').Append(capture?.Update ?? 0)
                    .Append(',').Append(capture?.Draws.Count ?? -1).Append(',').Append(capture?.VertexCount ?? -1)
                    .Append(',').Append(sum.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(',').Append(capture?.GlowAfterMain == true ? 1 : 0)
                    .Append(',').Append(draw?.Shown.Draws ?? -1).Append(',').Append(draw?.Shown.Textured ?? -1)
                    .Append(',').Append((s?.Camera.Pan ?? 0).ToString("F5", CultureInfo.InvariantCulture))
                    .Append(',').Append((s?.Camera.ShiftX ?? 0).ToString("F5", CultureInfo.InvariantCulture))
                    .Append(',').Append((s?.Camera.ShiftY ?? 0).ToString("F5", CultureInfo.InvariantCulture));
                foreach (double c in cells) csv.Append(',').Append(c.ToString("F2", CultureInfo.InvariantCulture));
                csv.Append('\n');
                frames++;
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            long updates = (host.View.Current?.Update ?? 0) - firstUpdate;
            File.WriteAllText(Path.Combine(_dir, $"fps-{fps}.csv"), csv.ToString());
            for (int i = 0; i < kept.Count; i++)
            {
                // the classic intermediate alpha is a blend channel, not the picture's transparency
                var rgb = new Texture2D(kept[i].width, kept[i].height, TextureFormat.RGB24, false);
                rgb.SetPixels32(kept[i].GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(Path.Combine(_dir, $"fps-{fps}-frame-{i}.png"), rgb.EncodeToPNG());
                Destroy(rgb); Destroy(kept[i]);
            }
            string line = $" cap {fps}: {frames} frames in {elapsed:F2} s ({frames / elapsed:F1} fps), {updates} game updates, {empty} frame(s) with no effect drawn, {behind} with a capture older than the update shown, {_meshWarnings - warnings} refused mesh upload(s);";
            summary.Append(line);
            Debug.Log($"ffx selftest room-anim:{line} {Path.Combine(_dir, $"fps-{fps}.csv")}");
        }

        /// <summary>The picture's mean brightness (0..255) per cell of the grid, from every second pixel each way.</summary>
        private static void Brightness(Texture2D picture, double[] cells)
        {
            var raw = picture.GetRawTextureData<byte>();
            int width = picture.width, height = picture.height, size = raw.Length / Mathf.Max(width * height, 1);
            // a screenshot is RGB24 or RGBA32 (ARGB32 and BGRA32 put the colours elsewhere)
            int r = picture.format == TextureFormat.ARGB32 ? 1 : picture.format == TextureFormat.BGRA32 ? 2 : 0;
            int g = picture.format == TextureFormat.ARGB32 ? 2 : 1, b = picture.format == TextureFormat.ARGB32 ? 3 : picture.format == TextureFormat.BGRA32 ? 0 : 2;
            for (int cy = 0; cy < Rows; cy++)
                for (int cx = 0; cx < Columns; cx++)
                {
                    int x0 = cx * width / Columns, x1 = (cx + 1) * width / Columns, y0 = cy * height / Rows, y1 = (cy + 1) * height / Rows;
                    long total = 0;
                    int n = 0;
                    if (size >= 3)
                        for (int y = y0; y < y1; y += 2)
                            for (int x = x0, at = (y * width + x0) * size; x < x1; x += 2, at += 2 * size, n++)
                                total += raw[at + r] * 2 + raw[at + g] * 5 + raw[at + b];
                    // rows are stored bottom first: cell 0 is the picture's top left
                    cells[(Rows - 1 - cy) * Columns + cx] = n > 0 ? total / (8.0 * n) : 0;
                }
        }

        /// <summary>What the capture shown holds, once per frame rate: each draw's texture, size and place on the screen.</summary>
        private static void Describe(EffectDrawView draw, int fps)
        {
            var capture = draw.Capture;
            var camera = StateView3D.ClassicCamera;
            var text = new StringBuilder($"ffx selftest room-anim: cap {fps}: capture {capture.Update} has {capture.Draws.Count} draw(s), {draw.Shown.Draws} drawn:");
            for (int i = 0; i < capture.Draws.Count && i < 80; i++)
            {
                var d = capture.Draws[i];
                Vector2 low = new(float.MaxValue, float.MaxValue), high = new(float.MinValue, float.MinValue);
                float alpha = 0;
                for (int k = d.First; k < d.First + d.Vertices; k++)
                {
                    alpha += capture.Colours[k].a;
                    if (camera == null) continue;
                    var p = camera.WorldToScreenPoint(capture.Positions[k]);
                    if (p.z <= 0) continue;
                    low = Vector2.Min(low, new Vector2(p.x, Screen.height - p.y)); high = Vector2.Max(high, new Vector2(p.x, Screen.height - p.y));
                }
                text.Append($"\n  {i}: {draw.IdOf(i) ?? "-"} pass {d.Pass} flags 0x{d.Flags:x} {d.Vertices} vertices, mean alpha {(d.Vertices > 0 ? alpha / d.Vertices : 0):F3}, "
                    + $"x {low.x:F0}..{high.x:F0} y {low.y:F0}..{high.y:F0}, {d.Texture}");
            }
            Debug.Log(text.ToString());
        }

        // ---- walking to another room (after lane map's MapSelfTest.Walk) -----------------------------------------------

        private static Vector3? Player(GameHost host)
        {
            foreach (var actor in host.View.Actors())
                if (actor.Actor.Player) return actor.Root.Origin;
            return null;
        }

        private IEnumerator Walk(GameHost host, List<int> targets, Func<bool> late)
        {
            while (!late() && (!Settled(host) || Player(host) == null)) yield return null;
            if (late() || host.View.Current is not { } here || host.Game is not { } game) { _error = $"timed out before the walk: {Where(host)}"; yield break; }
            string from = here.World.Level;
            var data = MapData.Parse(game.ClassicMapGameData(from), here.World.Map);
            MapExit? found = null;
            var leads = new List<string>();
            if (data != null)
                foreach (var e in data.Exits)
                {
                    leads.Add(string.Join("/", e.Maps));
                    if (found == null && Array.Exists(e.Maps, targets.Contains)) found = e;
                }
            if (data?.Walk == null || found is not { } door)
            { _error = $"{from} has no exit to map {string.Join("/", targets)} (its exits lead to {string.Join(", ", leads)})"; yield break; }
            var at = Player(host)!.Value;
            var way = MapRoute.Find(data.Walk, at, door.Middle);
            if (way.Count == 0) { _error = $"no open floor joins the player at {at:F0} to the exit at {door.Middle:F0} in {from}"; yield break; }
            // the trigger is a line to cross: keep going past it
            var through = Flat(door.Middle - (way.Count > 1 ? way[way.Count - 2] : at));
            way.Add(door.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);
            Debug.Log($"ffx selftest room-anim: walking {way.Count} step(s) in {from} from {at:F0} to the exit to map {string.Join("/", targets)} at {door.Middle:F0}");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue, dodge = 0;
            double progressed = Time.realtimeSinceStartupAsDouble, tapped = 0, moved = progressed, dodgeUntil = 0, told = 0;
            var last = at;
            int flips = 0, dodges = 0;
            while (!late() && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || Player(host) is not { } p)
                {
                    // someone speaks on the way: let go, and confirm until control comes back
                    Steer(host, Vector3.zero, side);
                    if (now - tapped > .6) { host.TapUpdates(0x1c, 2); tapped = now; }
                    progressed = moved = now;
                    yield return null;
                    continue;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                int aim = Mathf.Min(near + 1, way.Count - 1);
                while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 36) aim++;
                var towards = Flat(way[aim] - p);
                float left = towards.magnitude + (way.Count - 1 - aim) * 1000f;
                if (left < best - 1) { best = left; progressed = now; flips = 0; }
                if (Flat(p - last).sqrMagnitude > 1) { last = p; moved = now; }
                if (now >= dodgeUntil && now - moved > .7)
                {
                    // held up by a person or a prop the walk mesh does not know: step round it, one side then the other
                    dodges++;
                    dodge = (dodges % 2 == 1 ? 1 : -1) * Mathf.Min(55 + 10 * (dodges / 2), 110);
                    dodgeUntil = now + .5 + .15 * (dodges / 2);
                    moved = now;
                }
                else if (now - progressed > 9)
                {
                    // no nearer for nine seconds: the keys' left and right are the other way round here
                    if (++flips > 2) { _error = $"the player is stuck at {p:F0} in {from}, step {aim} of {way.Count}"; break; }
                    side = -side; best = float.MaxValue; progressed = now;
                }
                if (now - told > 3) { told = now; Debug.Log($"ffx selftest room-anim: at {p:F0}, step {aim} of {way.Count}, {towards.magnitude:F0} to it, {dodges} step(s) round something"); }
                Steer(host, now < dodgeUntil ? Quaternion.Euler(0, dodge, 0) * towards : towards, side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            if (_error != null) yield break;
            double arrive = Time.realtimeSinceStartupAsDouble;
            while (!late() && !(Settled(host) && host.View.Current!.World.Level != from))
            {
                // a scene on the way in: confirm its lines
                if (host.View.Current is { } s && !s.World.MapChange && !s.World.PlayerControl && Time.realtimeSinceStartupAsDouble - arrive > .6)
                { host.TapUpdates(0x1c, 2); arrive = Time.realtimeSinceStartupAsDouble; }
                yield return null;
            }
            if (late()) _error = $"the walk from {from} to map {string.Join("/", targets)} did not arrive: {Where(host)}";
            else Debug.Log($"ffx selftest room-anim: walked from {from} to {Where(host)}");
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        /// <summary>Holds the arrow keys for a direction on the ground, as the game's camera sees it (zero: lets go).</summary>
        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > .38f); Hold(host, 1, ahead < -.38f); Hold(host, 2, across < -.38f); Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private void Finish(bool pass, string why)
        {
            if (GameHost.Instance is { } host) { Steer(host, Vector3.zero, 1); host.Capture(this, false); }
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (room-anim: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
