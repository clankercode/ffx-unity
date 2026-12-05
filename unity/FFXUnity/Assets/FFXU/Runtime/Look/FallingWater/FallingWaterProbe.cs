// FFXU (lane R10, falling-water): the survey's probe: finds what may be falling water in a room and frames it.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using FFXU.Runtime.SelfTests;
using UnityEngine;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Lane R10: <c>--falling-water-probe=DIR</c> (dev builds, the survey). Once the room settles (after
    /// <c>--falling-water-walk=MAP,...</c> and <c>--battle=F,G,N</c> when given) it logs every effect id drawn with its
    /// size and shape, and every scrolling map material with its upright share and area, marks what the rule
    /// (<see cref="FallingWaterRules"/>) takes, and frames each candidate: the listed effects together, each fall
    /// surface, and the tallest unlisted effects (<c>--falling-water-probe-top=N</c>, 4 by default). One picture each,
    /// <c>DIR/&lt;room&gt;-&lt;n&gt;-&lt;what&gt;.png</c>, plus the game's own view. Exits 0.
    /// </summary>
    internal sealed class FallingWaterProbe : MonoBehaviour
    {
        internal static string? Wanted => GameSettings.Arg("falling-water-probe");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Wanted is not { Length: > 0 } || GameHost.Instance == null) return;
            var go = new GameObject("FFXU falling-water probe");
            DontDestroyOnLoad(go);
            go.AddComponent<FallingWaterProbe>();
        }

        private bool _started, _battle;
        private string _dir = "";
        private readonly StringBuilder _report = new StringBuilder();

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            _dir = Path.GetFullPath(Path.Combine(Paths.Data, Wanted!));
            Directory.CreateDirectory(_dir);
            StartCoroutine(Run(host));
        }

        private bool Settled(GameHost host) => host.View.Current is { } s && (s.World.PlayerControl || _battle && s.World.Battle)
            && !s.World.MapChange && StateView3D.Instance?.MapLevel == s.World.Level;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !Settled(host)) yield return null;
            var walker = RoomAnimTest.Walker(gameObject);
            foreach (var step in (GameSettings.Arg("falling-water-walk") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var targets = new List<int>();
                foreach (var w in step.Split('/')) if (int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m)) targets.Add(m);
                if (host.View.Current is { } now && targets.Contains(now.World.Map)) continue;
                yield return walker.Walk(host, targets, Late);
                if (walker.Error != null) { Finish(false, "walk: " + walker.Error); yield break; }
                while (!Late() && !Settled(host)) yield return null;
            }
            if (GameSettings.Arg("battle") is { } battle)
            {
                var p = battle.Split(',');
                if (p.Length != 3 || host.Game?.RequestBattle(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture),
                    int.Parse(p[2], CultureInfo.InvariantCulture)) != true) { Finish(false, "the battle was refused"); yield break; }
                _battle = true;
                while (!Late() && host.View.Current is not { World: { Battle: true } }) yield return null;
                while (!Late() && !Settled(host)) yield return null;
                double wait = Time.realtimeSinceStartupAsDouble + GameSettings.Int("falling-water-battle-wait", 8);
                while (Time.realtimeSinceStartupAsDouble < wait) yield return null;
            }
            // the room's people, props and effects settle a moment after the room
            double settle = Time.realtimeSinceStartupAsDouble + 3;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            if (Late()) { Finish(false, "timed out before the room settled"); yield break; }
            yield return Probe(host);
            Finish(true, "probed");
        }

        private struct Group { public string Name; public Bounds Box; public int Draws, Vertices; public bool Listed; }

        private IEnumerator Probe(GameHost host)
        {
            var world = StateView3D.Instance!;
            string room = world.MapLevel.Trim('/').Replace('/', '-');
            var groups = new List<Group>();
            // the effects by id: their world box (the capture shown)
            var draw = EffectsRuntime.Instance?.Draw;
            var byId = new SortedDictionary<string, Group>(StringComparer.Ordinal);
            Bounds listed = default, sheets = default; bool anyListed = false, anySheet = false;
            if (draw != null)
            {
                var c = draw.Capture;
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    string id = draw.IdOf(i) ?? "-";
                    var d = c.Draws[i];
                    if (!byId.TryGetValue(id, out var g)) g = new Group { Name = id, Box = new Bounds(c.Positions[d.First], Vector3.zero), Listed = FallingWaterRules.Effect(id) };
                    for (int k = d.First; k < d.First + d.Vertices; k++) if (Valid(c.Positions[k])) g.Box.Encapsulate(c.Positions[k]);
                    g.Draws++; g.Vertices += d.Vertices;
                    byId[id] = g;
                    if (g.Listed) { if (!anyListed) { listed = g.Box; anyListed = true; } else listed.Encapsulate(g.Box); }
                    if (FallingWaterRules.Effect(id, out var kind) && kind == FallingWaterRules.Part.Sheet)
                    { if (!anySheet) { sheets = g.Box; anySheet = true; } else sheets.Encapsulate(g.Box); }
                }
            }
            _report.AppendLine($"{room}: {byId.Count} effect id(s)");
            foreach (var g in byId.Values)
                _report.AppendLine(FormattableString.Invariant(
                    $"  fx {g.Name}: {g.Draws} draw(s), {g.Vertices} vertices, size {g.Box.size.x:F0} x {g.Box.size.y:F0} x {g.Box.size.z:F0} at {g.Box.center:F0}, listed {g.Listed}"));
            if (anyListed) groups.Add(new Group { Name = "listed-effects", Box = listed, Listed = true });
            if (anySheet) groups.Add(new Group { Name = "listed-sheets", Box = sheets, Listed = true });
            // the map's scrolling materials
            var triangles = new List<int>();
            var vertices = new List<Vector3>();
            foreach (var part in world.MapParts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                var mats = part.Renderer.sharedMaterials;
                for (int s = 0; s < mats.Length && s < part.Mesh.subMeshCount; s++)
                {
                    var m = mats[s];
                    if (m == null) continue;
                    bool water = m.shader != null && m.shader.name.EndsWith("/Water", StringComparison.Ordinal);
                    bool scrolls = m.IsKeywordEnabled("FFX_UV_ANIM") && m.HasProperty("_Scroll") && m.GetVector("_Scroll") != Vector4.zero || water;
                    if (!scrolls) continue;
                    float upright = 0, area = 0;
                    if (part.Mesh.isReadable)
                    {
                        part.Mesh.GetVertices(vertices); part.Mesh.GetTriangles(triangles, s);
                        var tf = part.Renderer.transform;
                        for (int v = 0; v < vertices.Count; v++) vertices[v] = tf.TransformPoint(vertices[v]);
                        (upright, area) = FallingWaterRules.Measure(vertices, triangles);
                    }
                    bool fall = FallingWaterRules.IsFallSurface(true, upright, area,
                        Mathf.Max(part.Renderer.bounds.size.x, part.Renderer.bounds.size.z));
                    string name = $"{(water ? "water" : "uvanim")}-{part.Renderer.name}-{s}";
                    _report.AppendLine(FormattableString.Invariant(
                        $"  map {name}: material {m.name}, upright {upright:F2}, area {area:F0}, readable {part.Mesh.isReadable}, box {part.Renderer.bounds.size:F0} at {part.Renderer.bounds.center:F0}, fall {fall}"));
                    if (fall) groups.Add(new Group { Name = "surface-" + Safe(name), Box = part.Renderer.bounds, Listed = true });
                }
            }
            // the tallest unlisted effects: what the list may be missing
            var tall = new List<Group>();
            foreach (var g in byId.Values) if (!g.Listed && g.Name != "-" && g.Box.size.y > 20 && g.Box.size.y < 5000) tall.Add(g);
            tall.Sort((a, b) => (b.Box.size.y / Mathf.Max(1, Mathf.Max(b.Box.size.x, b.Box.size.z))).CompareTo(a.Box.size.y / Mathf.Max(1, Mathf.Max(a.Box.size.x, a.Box.size.z))));
            int top = GameSettings.Int("falling-water-probe-top", 4);
            for (int i = 0; i < tall.Count && i < top; i++) groups.Add(new Group { Name = "fx-" + tall[i].Name, Box = tall[i].Box });
            // the game's own view, then each group framed
            yield return Shot($"{room}-0-game");
            int n = 1;
            foreach (var g in groups)
            {
                Frame(world, g.Box);
                for (int f = 0; f < 6; f++) yield return null;
                yield return Shot($"{room}-{n++}-{g.Name}");
            }
            world.CloseUp = null;
        }

        /// <summary>Puts the check camera where it sees <paramref name="box"/> whole, from the game camera's side.</summary>
        private static void Frame(StateView3D world, Bounds box)
        {
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return;
            Vector3 from = camera.transform.position, at = box.center;
            Vector3 dir = at - from; dir.y *= .3f;
            if (dir.sqrMagnitude < 1e-3f) dir = camera.transform.forward;
            dir.Normalize();
            // 30° field of view (CloseUp's): the box's radius fills about 70% of the height
            float radius = Mathf.Max(box.extents.magnitude, 10);
            float distance = radius / Mathf.Tan(15 * Mathf.Deg2Rad) / .85f;
            world.CloseUp = (at - dir * distance + Vector3.up * radius * .15f, at);
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(Path.Combine(_dir, name + ".png"), rgb.EncodeToPNG());
                Destroy(rgb);
            }
            finally { Destroy(rgba); }
            _report.AppendLine($"  picture {name}.png");
        }

        private static bool Valid(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z) && p.sqrMagnitude < 1e10f;
        private static string Safe(string s)
        {
            var b = new StringBuilder(s.Length);
            foreach (char ch in s) b.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
            return b.Length > 60 ? b.ToString(0, 60) : b.ToString();
        }

        private void Finish(bool pass, string why)
        {
            if (StateView3D.Instance is { } w) w.CloseUp = null;
            File.WriteAllText(Path.Combine(_dir, "probe.txt"), _report.ToString());
            Debug.Log("ffx falling-water probe:\n" + _report);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (falling-water probe: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
