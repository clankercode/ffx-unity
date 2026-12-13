// FFXU (lane R10, falling-water): the survey's probe: finds what may be falling water in a room and frames it.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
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
        internal static string? Wanted => BuildFlavor.IsDev ? GameSettings.Arg("falling-water-probe") : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Wanted is not { Length: > 0 } || GameHost.Instance == null) return;
            var go = new GameObject("FFXU falling-water probe");
            DontDestroyOnLoad(go);
            go.AddComponent<FallingWaterProbe>();
        }

        private bool _started;
        private string _dir = "";
        private readonly StringBuilder _report = new StringBuilder();
        private readonly FallingWaterPlace _place = new FallingWaterPlace();

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            _dir = Path.GetFullPath(Path.Combine(Paths.Data, Wanted!));
            Directory.CreateDirectory(_dir);
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            yield return _place.Reach(host, gameObject, Late);
            if (_place.Error != null) { Finish(false, _place.Error); yield break; }
            yield return Probe(host);
            int trace = GameSettings.Int("falling-water-probe-trace", 0);
            if (trace > 0) yield return Trace(host, trace);
            if (GameSettings.Int("falling-water-probe-clip", 0) is int clip && clip > 0) yield return Clips(host, clip);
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
                    int visible = d.VisibleVertices;
                    if (visible <= 0) continue;
                    if (!byId.TryGetValue(id, out var g)) g = new Group { Name = id, Box = new Bounds(c.Positions[d.First], Vector3.zero), Listed = FallingWaterRules.Effect(id) };
                    for (int k = d.First; k < d.First + visible; k++) if (Valid(c.Positions[k])) g.Box.Encapsulate(c.Positions[k]);
                    g.Draws++; g.Vertices += visible;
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
                FallingWaterPlace.Frame(world, g.Box);
                for (int f = 0; f < 6; f++) yield return null;
                yield return Shot($"{room}-{n++}-{g.Name}");
            }
            world.CloseUp = null;
        }

        /// <summary>
        /// How the listed draws move: for <paramref name="updates"/> captures in a row, each listed id's draws, vertices,
        /// mean and range of UV, the centre of its positions and its mean colour (one line each).
        /// </summary>
        // lane B296 census: per traced id, updates seen, draws held, draws the quad-by-quad exception drew whole
        private readonly SortedDictionary<string, (int Seen, int Held, int Paired, long Last)> _census = new(StringComparer.Ordinal);

        private IEnumerator Trace(GameHost host, int updates)
        {
            var draw = EffectsRuntime.Instance?.Draw;
            if (draw == null) yield break;
            long last = -1;
            for (int n = 0; n < updates;)
            {
                yield return null;
                var c = draw.Capture;
                if (c.Update == last) continue;
                last = c.Update; n++;
                var acc = new SortedDictionary<string, (int Draws, int V, Vector2 Uv, Vector2 Lo, Vector2 Hi, Vector3 P, Color Col, string Tex)>(StringComparer.Ordinal);
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    string? id = draw.IdOf(i);
                    if (!Traced(id)) continue;
                    var d = c.Draws[i];
                    int visible = d.VisibleVertices;
                    if (visible <= 0) continue;
                    acc.TryGetValue(id!, out var a);
                    if (a.Draws == 0) { a.Lo = new Vector2(1e9f, 1e9f); a.Hi = -a.Lo; a.Tex = Path.GetFileName(d.Texture ?? ""); }
                    for (int k = d.First; k < d.First + visible; k++)
                    {
                        var uv = c.Uvs[k]; a.Uv += uv; a.Lo = Vector2.Min(a.Lo, uv); a.Hi = Vector2.Max(a.Hi, uv);
                        if (Valid(c.Positions[k])) a.P += c.Positions[k];
                        a.Col += c.Colours[k];
                    }
                    a.Draws++; a.V += visible;
                    acc[id!] = a;
                }
                // lane B296 census: per id, the updates seen, those with a held growth, and those the quad-by-quad
                // exception drew whole (written once at the end of the trace)
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    string? id = draw.IdOf(i);
                    if (!Traced(id)) continue;
                    _census.TryGetValue(id!, out var t);
                    if (t.Last != c.Update) { t.Seen++; t.Last = c.Update; }
                    if (c.Draws[i].HeldVertices > 0) t.Held++;
                    _census[id!] = t;
                }
                foreach (int i in draw.GrowthPaired)
                    if (i < c.Draws.Count && draw.IdOf(i) is { } pid && Traced(pid) && _census.TryGetValue(pid, out var t)) { t.Paired++; _census[pid] = t; }
                // lane B296: --falling-water-probe-dump=ID writes that id's every vertex (colour, UV, point, whether a
                // drawn primitive uses it) for each traced update to DIR/dump.txt
                if (GameSettings.Arg("falling-water-probe-dump") is { Length: > 0 } dumpId) Dump(draw, c, dumpId);
                _report.AppendLine($"  trace update {c.Update}:");
                foreach (var kv in acc)
                {
                    var a = kv.Value; float v = Mathf.Max(1, a.V);
                    _report.AppendLine(FormattableString.Invariant(
                        $"    {kv.Key}: {a.Draws}d {a.V}v uv {a.Uv.x / v:F3},{a.Uv.y / v:F3} [{a.Lo.x:F2}..{a.Hi.x:F2}, {a.Lo.y:F2}..{a.Hi.y:F2}] p {(a.P / v).x:F1},{(a.P / v).y:F1},{(a.P / v).z:F1} col {a.Col.r / v:F2},{a.Col.g / v:F2},{a.Col.b / v:F2},{a.Col.a / v:F2} {a.Tex}"));
                }
            }
            int paired = 0;
            foreach (var kv in _census)
            {
                var t = kv.Value; paired += t.Paired;
                _report.AppendLine(FormattableString.Invariant(
                    $"  census {kv.Key}: seen {t.Seen} updates, held {t.Held} draws, drawn whole by the pair rule {t.Paired}"));
            }
            _report.AppendLine(FormattableString.Invariant($"  census total: {_census.Count} ids, {paired} draws drawn whole by the pair rule"));
        }

        private void Dump(EffectDrawView draw, EffectDrawView.Frame c, string id)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < c.Draws.Count; i++)
            {
                if (draw.IdOf(i) != id) continue;
                var d = c.Draws[i];
                var used = new HashSet<int>();
                for (int k = 0; k < d.IndexCount; k++) used.Add(c.Indices[d.IndexFirst + k]);
                sb.AppendLine(FormattableString.Invariant(
                    $"update {c.Update} draw {i} key {d.Key:X} vertices {d.Vertices} held {d.HeldVertices} indices {d.IndexCount} pass {d.Pass}"));
                for (int k = 0; k < d.Vertices; k++)
                {
                    int v = d.First + k;
                    Color col = c.Colours[v]; Vector2 uv = c.Uvs[v]; Vector3 p = c.Positions[v];
                    sb.AppendLine(FormattableString.Invariant(
                        $"  {k,3} {(used.Contains(k) ? 'i' : '.')} col {col.r:F3},{col.g:F3},{col.b:F3},{col.a:F3} uv {uv.x:F3},{uv.y:F3} p {p.x:F1},{p.y:F1},{p.z:F1}"));
                }
            }
            File.AppendAllText(Path.Combine(_dir, "dump.txt"), sb.ToString());
        }

        /// <summary>
        /// Lane B296: <c>--falling-water-probe-ids=ID,...</c> names the effects to trace and frame (any id, listed or
        /// not; a trailing <c>*</c> takes every id starting so); without it the trace takes the listed falls.
        /// </summary>
        private static readonly string[] Ids = (GameSettings.Arg("falling-water-probe-ids") ?? "")
            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

        private static bool Traced(string? id)
        {
            if (id == null) return false;
            if (Ids.Length == 0) return FallingWaterRules.Effect(id);
            foreach (var want in Ids)
                if (want.EndsWith("*", StringComparison.Ordinal) ? id.StartsWith(want.Substring(0, want.Length - 1), StringComparison.Ordinal)
                        : id == want) return true;
            return false;
        }

        /// <summary>
        /// Lane B296: <c>--falling-water-probe-clip=S</c> keeps S seconds of 60 fps frames of the traced effects
        /// (framed on their box; the game's camera when <c>--falling-water-probe-view=game</c>) at each speed of
        /// <c>--falling-water-probe-speeds=1,2</c>, in each look of <c>--falling-water-probe-looks=remastered,classic</c>:
        /// <c>DIR/&lt;look&gt;-x&lt;speed&gt;/0000.jpg</c>.
        /// </summary>
        private IEnumerator Clips(GameHost host, int seconds)
        {
            var world = StateView3D.Instance!;
            var draw = EffectsRuntime.Instance?.Draw;
            if (GameSettings.Arg("falling-water-probe-view") != "game" && draw != null)
            {
                var c = draw.Capture;
                Bounds box = default; bool any = false;
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    if (!Traced(draw.IdOf(i))) continue;
                    var d = c.Draws[i];
                    for (int k = d.First; k < d.First + d.VisibleVertices && k < c.VertexCount; k++)
                        if (Valid(c.Positions[k])) { if (!any) { box = new Bounds(c.Positions[k], Vector3.zero); any = true; } else box.Encapsulate(c.Positions[k]); }
                }
                if (any) FallingWaterPlace.Frame(world, box);
            }
            foreach (var d in FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None)) d.enabled = false;
            foreach (var cv in FindObjectsByType<Canvas>(FindObjectsSortMode.None)) cv.enabled = false;
            var recorder = new FallingWaterClip();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var look in (GameSettings.Arg("falling-water-probe-looks") ?? "remastered").Split(','))
            {
                LiveLook.Set(look == "classic", "falling-water probe");
                foreach (var sp in (GameSettings.Arg("falling-water-probe-speeds") ?? "1").Split(','))
                {
                    if (!double.TryParse(sp, System.Globalization.NumberStyles.Float, inv, out double speed)) continue;
                    host.Game?.SetSpeed(speed);
                    double settle = Time.realtimeSinceStartupAsDouble + 1;
                    while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
                    string name = FormattableString.Invariant($"{look}-x{speed:0.#}");
                    yield return recorder.Record(Path.Combine(_dir, name), seconds, _ => { });
                    _report.AppendLine(FormattableString.Invariant(
                        $"  clip {name}: {recorder.Kept} frames, frame gap median {recorder.Median:F1} ms, p95 {recorder.P95:F1} ms"));
                }
            }
            host.Game?.SetSpeed(1);
            world.CloseUp = null;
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
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
