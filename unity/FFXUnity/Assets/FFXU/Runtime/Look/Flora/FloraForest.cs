#nullable enable
// FFXU (lane B549, macalania-forest): Macalania Woods (mcfr*) in the Remastered look. The B404 pieces are gone from the
// forest (they read as a carpet and, on sloped roots, hung in the air: the owner's mcfr00 report); in their place:
//   1. more of the game's own crystal plants: clusters of the room's own crystal-plant cards, copied whole (same mesh,
//      same textures, the room's own plant material) to trunk bases, root joins and path edges, each rooted on the
//      surface under it, clear of the walk floor, with the sway the game's own plants get;
//   2. light: each crystal (the game's and ours) casts a soft pool of its own colour on the ground and bark near it,
//      the rest of the room a touch darker ("richer, not brighter");
//   3. living wood: the bark's own grain glows faintly in patches (an emission term from the texture's high-pass,
//      masked by world noise and by height over the walk floor), as mcfr04 already does in the game;
//   4. air: a few slow motes by the plants and faint shafts where the canopy opens over the path.
// Visual only (no GameObjects, colliders, walk mesh or game state): everything is drawn by the flora pass, in the
// Remastered look only. Classic never sees it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraForest : IDisposable
    {
        /// <summary>Unity units per metre (the room's map root is scaled 10).</summary>
        internal const float UnitsPerMetre = 10f;
        /// <summary>Crystal lights a room uploads (the overlay shader's array size).</summary>
        internal const int MaxLights = 32;

        // ---- strengths: --flora-forest= ------------------------------------------------------------------------------

        /// <summary>x light pools, y living wood, z plants (share of the planned count), w air (motes and shafts).</summary>
        internal static readonly Vector4 DefaultStrengths = new Vector4(1f, 1f, 1f, 1f);

        /// <summary>Whether <c>--flora-forest=</c> turns the forest layer off (<c>off</c>, <c>classic</c>, <c>none</c>).</summary>
        internal static bool IsOff(string? value)
        {
            var v = (value ?? "").Trim();
            return string.Equals(v, "off", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "classic", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "none", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The layer's strengths from <c>--flora-forest=</c>: a preset (<c>rich</c> the default, <c>subtle</c>, <c>strong</c>,
        /// <c>plants</c>, <c>light</c>, <c>wood</c>, <c>air</c>) or up to four numbers <c>pools,wood,plants,air</c> (0..3, missing
        /// ones 1). Anything else is the default.
        /// </summary>
        internal static Vector4 ParseStrengths(string? value)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            switch (v)
            {
                case "": case "on": case "rich": case "auto": return DefaultStrengths;
                case "subtle": return new Vector4(.6f, .6f, .7f, .6f);
                case "strong": return new Vector4(1.6f, 1.6f, 1.3f, 1.5f);
                case "plants": return new Vector4(0f, 0f, 1f, 0f);
                case "light": return new Vector4(1f, 0f, 0f, 1f);
                case "wood": return new Vector4(0f, 1f, 0f, 0f);
                case "air": return new Vector4(0f, 0f, 0f, 1f);
                case "off": case "classic": case "none": return Vector4.zero;
            }
            var parts = v.Split(',');
            if (parts.Length > 4) return DefaultStrengths;
            var r = DefaultStrengths;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) || float.IsNaN(f) || float.IsInfinity(f))
                    return DefaultStrengths;
                r[i] = Mathf.Clamp(f, 0f, 3f);
            }
            return r;
        }

        internal static readonly string? Arg = GameSettings.Arg("flora-forest");
        internal static Vector4 Strengths = ParseStrengths(Arg);

        // ---- the worker's inputs ---------------------------------------------------------------------------------------

        /// <summary>One submesh of the room: its mesh data (local), where it stands, its material and what the classifier
        /// says it is.</summary>
        internal sealed class SourceMesh
        {
            public Vector3[] Vertices = Array.Empty<Vector3>();
            public Vector3[]? Normals;
            public Vector2[]? Uvs;
            public Color[]? Colours;
            public int[] Triangles = Array.Empty<int>();
            public Matrix4x4 ToWorld = Matrix4x4.identity;
            public int MaterialIndex;
            public SceneKind Kind;
        }

        /// <summary>What the worker knows of one material.</summary>
        internal struct MatFacts
        {
            public SceneKind Kind;
            public float Saturation, Luminance;
            /// <summary>The texture's brightest colour times the material colour (a crystal's own light); black unknown.</summary>
            public Color Glow;
            /// <summary>Drawn solid or cut with depth written (the overlay may draw over it); blended surfaces never.</summary>
            public bool Opaque;
        }

        internal sealed class Inputs
        {
            public string Room = "";
            public readonly List<SourceMesh> Sources = new List<SourceMesh>();
            public MatFacts[] Materials = Array.Empty<MatFacts>();
            /// <summary>(distance to the walk floor, the floor's height) at a point, world units; null: no walk floor.</summary>
            public Func<float, float, Vector2>? Field;
            /// <summary>Points on the walk floor (shafts stand on them).</summary>
            public readonly List<Vector3> WalkPoints = new List<Vector3>();
            /// <summary>False where nothing may stand (under water).</summary>
            public Func<Vector3, bool>? Accept;
            public Vector4 Strengths = DefaultStrengths;
            public bool High = true;
        }

        // ---- kinds ----------------------------------------------------------------------------------------------------

        /// <summary>The game's crystal plants: the cards the copies are made from.</summary>
        internal static bool IsPlant(SceneKind k) => k == SceneKind.CrystalFoliage;

        /// <summary>Crystal that lights the ground near it (plants; a tree's crystal only where it hangs low).</summary>
        internal static bool IsCrystal(SceneKind k) => k == SceneKind.CrystalFoliage || k == SceneKind.CrystalTree;

        /// <summary>Solid surfaces a plant can stand on and a pool of light falls on.</summary>
        internal static bool IsSurface(SceneKind k) => k is SceneKind.GroundSoil or SceneKind.GroundGrass or SceneKind.GroundSand
            or SceneKind.GroundRock or SceneKind.GroundCrystal or SceneKind.GroundIce or SceneKind.GroundWood or SceneKind.GroundPaving
            or SceneKind.Mound or SceneKind.Trunk or SceneKind.Prop or SceneKind.Wall;

        /// <summary>Surfaces a copy may root on: roots, trunk bases, the forest floor (not walls or paving).</summary>
        internal static bool IsRootGround(SceneKind k) => k is SceneKind.Mound or SceneKind.Trunk or SceneKind.GroundCrystal
            or SceneKind.GroundSoil or SceneKind.GroundRock or SceneKind.GroundGrass or SceneKind.Prop;

        /// <summary>Bark: trunks, roots and the dark, grey props the forest is built of (the grain that glows).</summary>
        internal static bool IsWood(in MatFacts m) =>
            (m.Kind == SceneKind.Trunk || m.Kind == SceneKind.Mound || (m.Kind == SceneKind.Prop && m.Saturation < .25f)) && m.Luminance < .5f;

        // ---- the worker's output --------------------------------------------------------------------------------------

        /// <summary>One material's plant copies in one world-space mesh (the room's plant material draws it).</summary>
        internal sealed class PlantMesh
        {
            public int MaterialIndex;
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Color> Colours = new List<Color>();
            public Vector4[] Weights = Array.Empty<Vector4>();
            public readonly List<int> Triangles = new List<int>();
            public Bounds Bounds;
        }

        /// <summary>One material's surfaces near a light (or all of its bark) in world space: the light and wood overlay.</summary>
        internal sealed class OverlayMesh
        {
            public int MaterialIndex;
            public bool Wood;
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Color> Colours = new List<Color>();
            /// <summary>Metres over the walk floor under each vertex (the living wood fades up the trunk).</summary>
            public readonly List<Vector2> Heights = new List<Vector2>();
            public readonly List<int> Triangles = new List<int>();
            public Bounds Bounds;
        }

        internal struct CrystalLight
        {
            public Vector3 Position;
            /// <summary>World units.</summary>
            public float Radius;
            public Color Colour;
            public bool Ours;
            public float Weight;
        }

        /// <summary>A mote (kind 0) by a plant or a shaft (kind 1) standing on the walk floor.</summary>
        internal struct AirItem
        {
            public Vector3 Position;
            public float Size, Seed, Length;
            public int Kind;
            public Color Colour;
        }

        internal sealed class BuiltData
        {
            public readonly List<PlantMesh> Plants = new List<PlantMesh>();
            public readonly List<OverlayMesh> Overlays = new List<OverlayMesh>();
            public readonly List<CrystalLight> Lights = new List<CrystalLight>();
            public readonly List<AirItem> Air = new List<AirItem>();
            public Color WoodColour = new Color(.35f, .95f, .9f, 1f);
            public int GameClusters, Donors, Placed, PlantTriangles, Refused, WoodMats, OverlayTriangles, Motes, Shafts;
            public readonly Dictionary<string, int> RefusedWhy = new Dictionary<string, int>();
            public string Log = "";
            public bool IsEmpty => Plants.Count == 0 && Overlays.Count == 0 && Air.Count == 0;
        }

        // ---- the worker: clusters of the game's crystal plants ----------------------------------------------------------

        /// <summary>A plant of the game's: welded card islands near each other, across materials, in world space.</summary>
        internal sealed class Cluster
        {
            public readonly List<(int Source, int[] Tris)> Parts = new List<(int, int[])>();
            public Bounds Bounds;
            public int Triangles;
            public Color Glow;
            public bool Tree;
            public Vector3 Base => new Vector3(Bounds.center.x, Bounds.min.y, Bounds.center.z);
            public float HeightMetres => Bounds.size.y / UnitsPerMetre;
            public float WidthMetres => Mathf.Max(Bounds.size.x, Bounds.size.z) / UnitsPerMetre;
        }

        private struct Island
        {
            public int Source;
            public int[] Tris;
            public Bounds Bounds;
        }

        /// <summary>Card islands nearer than this (metres) join one plant.</summary>
        internal const float JoinGapMetres = .15f;
        /// <summary>A plant is never wider than this or taller than <see cref="MaxClusterHeight"/> (metres): litter fields
        /// stay many plants, not one.</summary>
        internal const float MaxClusterWidth = 4f, MaxClusterHeight = 6f;

        /// <summary>The crystal sources' islands (welded by shared vertices and position), joined into plants.</summary>
        internal static List<Cluster> FindClusters(IReadOnlyList<SourceMesh> sources, MatFacts[] mats)
        {
            var islands = new List<Island>();
            for (int si = 0; si < sources.Count; si++)
            {
                var s = sources[si];
                if (!IsCrystal(s.Kind)) continue;
                foreach (var tris in IslandsOf(s))
                {
                    var b = new Bounds(s.ToWorld.MultiplyPoint3x4(s.Vertices[s.Triangles[tris[0] * 3]]), Vector3.zero);
                    foreach (int t in tris)
                        for (int k = 0; k < 3; k++) b.Encapsulate(s.ToWorld.MultiplyPoint3x4(s.Vertices[s.Triangles[t * 3 + k]]));
                    islands.Add(new Island { Source = si, Tris = tris, Bounds = b });
                }
            }
            // join islands whose boxes touch (within the gap), sweeping along x; a join that would grow a plant past its
            // largest size is refused, so a field of litter stays many plants
            islands.Sort((a, b) => a.Bounds.min.x.CompareTo(b.Bounds.min.x));
            int n = islands.Count;
            var parent = new int[n];
            var box = new Bounds[n];
            for (int i = 0; i < n; i++) { parent[i] = i; box[i] = islands[i].Bounds; }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            float gap = JoinGapMetres * UnitsPerMetre;
            for (int i = 0; i < n; i++)
            {
                var bi = islands[i].Bounds;
                for (int j = i + 1; j < n; j++)
                {
                    var bj = islands[j].Bounds;
                    if (bj.min.x > bi.max.x + gap) break;
                    if (bj.min.y > bi.max.y + gap || bi.min.y > bj.max.y + gap || bj.min.z > bi.max.z + gap || bi.min.z > bj.max.z + gap) continue;
                    if (islands[i].Source != islands[j].Source && sources[islands[i].Source].Kind != sources[islands[j].Source].Kind) continue;
                    int ri = Find(i), rj = Find(j);
                    if (ri == rj) continue;
                    var merged = box[ri];
                    merged.Encapsulate(box[rj]);
                    if (Mathf.Max(merged.size.x, merged.size.z) > MaxClusterWidth * UnitsPerMetre || merged.size.y > MaxClusterHeight * UnitsPerMetre) continue;
                    parent[ri] = rj;
                    box[rj] = merged;
                }
            }
            var byRoot = new Dictionary<int, Cluster>();
            var glowW = new Dictionary<int, float>();
            for (int i = 0; i < n; i++)
            {
                int r = Find(i);
                if (!byRoot.TryGetValue(r, out var c)) { byRoot[r] = c = new Cluster { Bounds = box[r] }; glowW[r] = 0f; }
                var isl = islands[i];
                c.Parts.Add((isl.Source, isl.Tris));
                c.Triangles += isl.Tris.Length;
                var src = sources[isl.Source];
                if (src.Kind == SceneKind.CrystalTree) c.Tree = true;
                int mi = src.MaterialIndex;
                if (mi >= 0 && mi < mats.Length && mats[mi].Glow.maxColorComponent > 0f)
                {
                    float w = isl.Tris.Length;
                    c.Glow += mats[mi].Glow * w;
                    glowW[r] += w;
                }
            }
            var result = new List<Cluster>(byRoot.Count);
            foreach (var kv in byRoot)
            {
                var c = kv.Value;
                float w = glowW[kv.Key];
                c.Glow = w > 0f ? c.Glow / w : new Color(.45f, .7f, 1f, 1f);
                c.Glow.a = 1f;
                result.Add(c);
            }
            // a stable order (the dictionary's is not): by base position
            result.Sort((a, b) => { int x = a.Base.x.CompareTo(b.Base.x); return x != 0 ? x : a.Base.z.CompareTo(b.Base.z); });
            return result;
        }

        /// <summary>The triangle islands of one submesh: triangles that share a vertex, or a position (the game splits
        /// a card's vertices at its UV seams), are one island. Each island is a list of triangle numbers.</summary>
        internal static List<int[]> IslandsOf(SourceMesh s)
        {
            int triCount = s.Triangles.Length / 3;
            var result = new List<int[]>();
            if (triCount == 0) return result;
            var parent = new int[s.Vertices.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            var welded = new Dictionary<(int, int, int), int>();
            for (int t = 0; t < triCount * 3; t++)
            {
                int vi = s.Triangles[t];
                var p = s.Vertices[vi];
                var key = (Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.y * 1000f), Mathf.RoundToInt(p.z * 1000f));
                if (welded.TryGetValue(key, out int other)) Join(vi, other); else welded[key] = vi;
            }
            for (int t = 0; t < triCount; t++) { Join(s.Triangles[t * 3], s.Triangles[t * 3 + 1]); Join(s.Triangles[t * 3 + 1], s.Triangles[t * 3 + 2]); }
            var groups = new Dictionary<int, List<int>>();
            var order = new List<int>();
            for (int t = 0; t < triCount; t++)
            {
                int r = Find(s.Triangles[t * 3]);
                if (!groups.TryGetValue(r, out var g)) { groups[r] = g = new List<int>(); order.Add(r); }
                g.Add(t);
            }
            foreach (int r in order) result.Add(groups[r].ToArray());
            return result;
        }

        // ---- the worker: the surfaces under things --------------------------------------------------------------------

        /// <summary>The room's solid surfaces in a grid over x and z: the height of the surface under a point.</summary>
        internal sealed class SurfaceGrid
        {
            private readonly float _cell;
            private readonly Dictionary<long, List<int>> _cells = new Dictionary<long, List<int>>();
            private readonly List<Vector3> _a = new List<Vector3>(), _b = new List<Vector3>(), _c = new List<Vector3>();
            private readonly List<SceneKind> _kinds = new List<SceneKind>();

            public SurfaceGrid(float cellUnits) { _cell = Mathf.Max(1f, cellUnits); }

            public int Count => _a.Count;

            private long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

            public void Add(Vector3 a, Vector3 b, Vector3 c, SceneKind kind)
            {
                int id = _a.Count;
                _a.Add(a); _b.Add(b); _c.Add(c); _kinds.Add(kind);
                int x0 = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) / _cell), x1 = Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) / _cell);
                int z0 = Mathf.FloorToInt(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) / _cell), z1 = Mathf.FloorToInt(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) / _cell);
                if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > 4096) return; // a huge sky or backdrop sheet: never a surface to stand on
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                    {
                        long k = Key(x, z);
                        if (!_cells.TryGetValue(k, out var list)) _cells[k] = list = new List<int>();
                        list.Add(id);
                    }
            }

            /// <summary>The highest surface under (x, z) at or below <paramref name="maxY"/>: its height and normal (facing up).
            /// False when there is none.</summary>
            public bool HeightAt(float x, float z, float maxY, out float y, out Vector3 normal) => Hit(x, z, maxY, float.NegativeInfinity, true, out y, out normal, out _);

            /// <summary>The lowest surface over (x, z) above <paramref name="minY"/>; false when the column is open.</summary>
            public bool CoverAbove(float x, float z, float minY, out float y) => Hit(x, z, float.PositiveInfinity, minY, false, out y, out _, out _);

            public bool Hit(float x, float z, float maxY, float minY, bool highest, out float y, out Vector3 normal, out SceneKind kind)
            {
                y = highest ? float.NegativeInfinity : float.PositiveInfinity;
                normal = Vector3.up;
                kind = SceneKind.Unknown;
                if (!_cells.TryGetValue(Key(Mathf.FloorToInt(x / _cell), Mathf.FloorToInt(z / _cell)), out var list)) return false;
                bool found = false;
                foreach (int id in list)
                {
                    var a = _a[id]; var b = _b[id]; var c = _c[id];
                    float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(d) < 1e-6f) continue; // seen edge-on from above: a wall face, never under anything
                    float l1 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / d;
                    float l2 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / d;
                    float l3 = 1f - l1 - l2;
                    if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) continue;
                    float h = l1 * a.y + l2 * b.y + l3 * c.y;
                    if (h > maxY || h < minY) continue;
                    if (highest ? h <= y : h >= y) continue;
                    y = h;
                    var nn = Vector3.Cross(b - a, c - a);
                    normal = nn.y < 0 ? -nn.normalized : nn.normalized;
                    kind = _kinds[id];
                    found = true;
                }
                return found;
            }
        }

        // ---- the worker: the plan --------------------------------------------------------------------------------------

        /// <summary>A copy keeps this far (metres) from the walk floor below head height, and its anchor this far
        /// (<see cref="MinFromWalk"/>) from the walkable area's edge: the path and the camera's view along it stay clear.</summary>
        internal const float ClearMetres = .7f, MinFromWalk = 1.1f, MaxFromWalk = 9f;
        /// <summary>The ground under a copy's base may fall away at most this far (metres) anywhere round it: a copy never
        /// hangs over a drop (the floating crystals of the owner's mcfr00 report).</summary>
        internal const float MaxDrop = .3f;
        /// <summary>A copy sinks this far (metres) into its surface, so its base meets the ground with no gap.</summary>
        internal const float SinkMetres = .08f;
        /// <summary>Copies stand at least this far apart (metres), and this far from the game's own plants.</summary>
        internal const float CopySpacing = 2.2f, GameSpacing = 1.3f;
        internal const int MaxPlantTriangles = 9000, MaxOverlayVertices = 600000;
        /// <summary>A donor is at least this tall for its width (an upright plant, not a lying shard).</summary>
        internal const float MinUpright = .6f;
        /// <summary>Under every point of the copy's lower part (this share of its height) the ground is at most
        /// <see cref="MaxGap"/> metres below the copy's base: no blade of it sticks out over a drop.</summary>
        internal const float LowShare = .4f, MaxGap = .35f;

        internal static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        /// <summary>Whether a donor plant suits copying: upright and plant-sized, not a whole tree, standing on the ground.</summary>
        internal static bool IsDonor(Cluster c, SurfaceGrid? surfaces)
        {
            if (c.Tree) return false;
            float h = c.HeightMetres, w = c.WidthMetres;
            if (h < .35f || h > 5f || w > 4.5f || c.Triangles < 4 || c.Triangles > 900) return false;
            // upright: a flat shard lying on a root is litter, and copied onto a slope one end hangs in the air
            if (h < MinUpright * w) return false;
            if (surfaces == null) return true;
            var b = c.Base;
            // grounded: a surface just under (or just over) its base
            return surfaces.HeightAt(b.x, b.z, b.y + .6f * UnitsPerMetre, out float y, out _) && y >= b.y - .6f * UnitsPerMetre;
        }

        /// <summary>
        /// Where a copy stands: on its surface (<paramref name="normal"/> up), turned by <paramref name="yaw"/> degrees, scaled,
        /// tilted a third of the way to the surface and sunk a little. Maps the donor's world points to the copy's.
        /// </summary>
        internal static Matrix4x4 Placement(Vector3 donorBase, Vector3 anchor, Vector3 normal, float yaw, float scale)
        {
            var up = Vector3.Slerp(Vector3.up, normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up, .33f);
            var turn = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.AngleAxis(yaw, Vector3.up);
            var at = anchor - up * (SinkMetres * UnitsPerMetre * scale);
            return Matrix4x4.TRS(at, turn, Vector3.one * scale) * Matrix4x4.Translate(-donorBase);
        }

        /// <summary>
        /// Why a placed copy is refused, or null: its base hangs over a drop or is shut under a surface, or it reaches the
        /// walk floor below head height. <paramref name="points"/> are the copy's world points.
        /// </summary>
        internal static string? Refusal(Vector3 anchor, float footRadius, IReadOnlyList<Vector3> points, SurfaceGrid surfaces,
            Func<float, float, Vector2>? field)
        {
            // the ground round the base: never more than MaxDrop below it, at eight points of a ring
            float drop = MaxDrop * UnitsPerMetre, r = footRadius;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * .25f;
                float x = anchor.x + Mathf.Cos(a) * r, z = anchor.z + Mathf.Sin(a) * r;
                if (!surfaces.HeightAt(x, z, anchor.y + .8f * UnitsPerMetre, out float y, out _) || y < anchor.y - drop) return "hangs";
            }
            // open above: nothing within 2.5 m over the base (not under a root's arch or a branch)
            if (surfaces.CoverAbove(anchor.x, anchor.z, anchor.y + .25f * UnitsPerMetre, out float over) && over < anchor.y + 2.5f * UnitsPerMetre)
                return "covered";
            // every point of the copy's lower part has ground just under it: a leaning blade never juts out over a drop
            if (points.Count > 0)
            {
                float top = float.NegativeInfinity;
                for (int i = 0; i < points.Count; i++) top = Mathf.Max(top, points[i].y);
                float low = anchor.y + (top - anchor.y) * LowShare, gap = MaxGap * UnitsPerMetre;
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i];
                    if (p.y > low) continue;
                    if (!surfaces.HeightAt(p.x, p.z, p.y + .5f * UnitsPerMetre, out float g, out _) || g < anchor.y - gap) return "juts";
                }
            }
            if (field != null)
            {
                float clear = ClearMetres * UnitsPerMetre;
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i];
                    var f = field(p.x, p.z);
                    if (p.y - f.y > 3f * UnitsPerMetre) continue; // over head height: it overhangs, never in the way
                    if (f.x < clear) return "walk";
                }
            }
            return null;
        }

        /// <summary>The worker's plan for a forest room.</summary>
        internal static BuiltData ComputeData(Inputs input)
        {
            var built = new BuiltData();
            var mats = input.Materials;
            var s = input.Strengths;
            var field = input.Field;
            var surfaces = new SurfaceGrid(2f * UnitsPerMetre);
            var trunkPoints = new List<Vector3>();
            var rootSamples = new List<(Vector3 A, Vector3 B, Vector3 C, float Area, SceneKind Kind)>();
            // the surfaces: every solid submesh (crystal cards are never ground)
            for (int si = 0; si < input.Sources.Count; si++)
            {
                var src = input.Sources[si];
                if (!IsSurface(src.Kind)) continue;
                var tris = src.Triangles;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    var a = src.ToWorld.MultiplyPoint3x4(src.Vertices[tris[t]]);
                    var b = src.ToWorld.MultiplyPoint3x4(src.Vertices[tris[t + 1]]);
                    var c = src.ToWorld.MultiplyPoint3x4(src.Vertices[tris[t + 2]]);
                    var n = Vector3.Cross(b - a, c - a);
                    float len = n.magnitude;
                    if (!(len > 1e-6f)) continue;
                    surfaces.Add(a, b, c, src.Kind);
                    float up = Mathf.Abs(n.y) / len;
                    if (src.Kind == SceneKind.Trunk && up < .5f) trunkPoints.Add((a + b + c) / 3f);
                    if (IsRootGround(src.Kind) && up > .62f) rootSamples.Add((a, b, c, len * .5f, src.Kind));
                }
            }
            var clusters = FindClusters(input.Sources, mats);
            built.GameClusters = clusters.Count;
            var donors = new List<Cluster>();
            foreach (var c in clusters) if (IsDonor(c, surfaces)) donors.Add(c);
            built.Donors = donors.Count;

            var placedBases = new List<Vector3>();
            var placedLights = new List<CrystalLight>();
            if (s.z > 0f && donors.Count > 0 && rootSamples.Count > 0)
                PlacePlants(input, built, surfaces, trunkPoints, rootSamples, clusters, donors, placedBases, placedLights);

            ChooseLights(input, built, clusters, placedLights);
            if (s.x > 0f || s.y > 0f) BuildOverlays(input, built);
            if (s.w > 0f) BuildAir(input, built, surfaces);
            built.WoodColour = WoodColourOf(clusters, built.Lights);
            built.Log = LogLine(input, built);
            return built;
        }

        private static void PlacePlants(Inputs input, BuiltData built, SurfaceGrid surfaces, List<Vector3> trunkPoints,
            List<(Vector3 A, Vector3 B, Vector3 C, float Area, SceneKind Kind)> rootSamples, List<Cluster> clusters, List<Cluster> donors,
            List<Vector3> placedBases, List<CrystalLight> placedLights)
        {
            var field = input.Field;
            var mats = input.Materials;
            // area-weighted points on the root ground, a deterministic sequence per room
            float total = 0f;
            foreach (var r in rootSamples) total += r.Area;
            uint seed = FloraRng.SeedAt(rootSamples[0].A, 549);
            int want = Mathf.Clamp(Mathf.RoundToInt(total / (.6f * .6f * UnitsPerMetre * UnitsPerMetre)), 200, input.High ? 6000 : 3000);
            var cumulative = new float[rootSamples.Count];
            float acc = 0f;
            for (int i = 0; i < rootSamples.Count; i++) { acc += rootSamples[i].Area; cumulative[i] = acc; }
            var trunkGrid = new Dictionary<long, List<Vector3>>();
            float tCell = 3f * UnitsPerMetre;
            long TKey(float x, float z) => ((long)Mathf.FloorToInt(x / tCell) << 32) ^ (uint)Mathf.FloorToInt(z / tCell);
            foreach (var p in trunkPoints)
            {
                long k = TKey(p.x, p.z);
                if (!trunkGrid.TryGetValue(k, out var l)) trunkGrid[k] = l = new List<Vector3>();
                l.Add(p);
            }
            float NearTrunk(Vector3 p)
            {
                float best = float.PositiveInfinity;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (trunkGrid.TryGetValue(TKey(p.x + dx * tCell, p.z + dz * tCell), out var l))
                            foreach (var q in l)
                            {
                                if (q.y < p.y - .5f * UnitsPerMetre || q.y > p.y + 2.5f * UnitsPerMetre) continue;
                                best = Mathf.Min(best, new Vector2(q.x - p.x, q.z - p.z).magnitude);
                            }
                return best / UnitsPerMetre;
            }

            var candidates = new List<(Vector3 P, Vector3 N, float Score, SceneKind Kind)>();
            for (int i = 0; i < want; i++)
            {
                float pick = FloraRng.Next(ref seed) * acc;
                int lo = 0, hi = cumulative.Length - 1;
                while (lo < hi) { int mid = (lo + hi) >> 1; if (cumulative[mid] < pick) lo = mid + 1; else hi = mid; }
                var t = rootSamples[lo];
                float u = FloraRng.Next(ref seed), v = FloraRng.Next(ref seed);
                if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                var p = t.A + (t.B - t.A) * u + (t.C - t.A) * v;
                // the top surface there (a root over the floor wins)
                if (!surfaces.HeightAt(p.x, p.z, p.y + .05f * UnitsPerMetre, out float y, out var n) || Mathf.Abs(y - p.y) > .05f * UnitsPerMetre) continue;
                if (n.y < .62f) continue;
                if (input.Accept != null && !input.Accept(p)) continue;
                float fromWalk = 0f, aboveWalk = 0f;
                if (field != null)
                {
                    var f = field(p.x, p.z);
                    fromWalk = f.x / UnitsPerMetre;
                    aboveWalk = (p.y - f.y) / UnitsPerMetre;
                }
                if (fromWalk < MinFromWalk || fromWalk > MaxFromWalk || aboveWalk > 2.5f || aboveWalk < -6f) continue;
                float edge = Smooth(MinFromWalk, 1.9f, fromWalk) * Mathf.Lerp(1f, .55f, Smooth(3.5f, 8f, fromWalk));
                float trunk = 1f + 1.2f * (1f - Smooth(.6f, 3f, NearTrunk(p)));
                float kind = t.Kind == SceneKind.Mound || t.Kind == SceneKind.Trunk ? 1.25f : t.Kind == SceneKind.GroundCrystal ? 1f : .85f;
                float score = edge * trunk * kind * (1f - .6f * Smooth(.5f, 2.5f, aboveWalk)) * Mathf.Lerp(.8f, 1.2f, FloraRng.Next(ref seed));
                if (score > .05f) candidates.Add((p, n, score, t.Kind));
            }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

            int target = Mathf.RoundToInt(Mathf.Clamp(clusters.Count * .55f, 6f, 30f) * Mathf.Clamp(input.Strengths.z, 0f, 3f));
            if (!input.High) target = Mathf.CeilToInt(target * .6f);
            var meshes = new Dictionary<int, PlantMesh>();
            var gameBases = new List<Vector3>();
            foreach (var c in clusters) gameBases.Add(c.Base);
            var points = new List<Vector3>();
            float copySpacing = CopySpacing * UnitsPerMetre, gameSpacing = GameSpacing * UnitsPerMetre;
            foreach (var cand in candidates)
            {
                if (built.Placed >= target || built.PlantTriangles >= MaxPlantTriangles) break;
                var p = cand.P;
                bool close = false;
                foreach (var q in placedBases) if (HorizontalDistance(p, q) < copySpacing && Mathf.Abs(p.y - q.y) < 2f * UnitsPerMetre) { close = true; break; }
                if (!close) foreach (var q in gameBases) if (HorizontalDistance(p, q) < gameSpacing && Mathf.Abs(p.y - q.y) < 2f * UnitsPerMetre) { close = true; break; }
                if (close) continue;
                uint ps = FloraRng.SeedAt(p, 1549);
                var donor = donors[(int)(FloraRng.Next(ref ps) * donors.Count) % donors.Count];
                if (built.PlantTriangles + donor.Triangles > MaxPlantTriangles) continue;
                float yaw = FloraRng.Next(ref ps) * 360f;
                float scale = Mathf.Lerp(.85f, 1.15f, FloraRng.Next(ref ps));
                var m = Placement(donor.Base, p, cand.N, yaw, scale);
                points.Clear();
                float foot = 0f;
                var b = donor.Base;
                foreach (var part in donor.Parts)
                {
                    var src = input.Sources[part.Source];
                    foreach (int t in part.Tris)
                        for (int k = 0; k < 3; k++)
                        {
                            var w = src.ToWorld.MultiplyPoint3x4(src.Vertices[src.Triangles[t * 3 + k]]);
                            if (w.y - b.y < .15f * donor.Bounds.size.y) foot = Mathf.Max(foot, HorizontalDistance(w, b));
                            points.Add(m.MultiplyPoint3x4(w));
                        }
                }
                float footRadius = Mathf.Clamp(foot * scale * .8f, .15f * UnitsPerMetre, .7f * UnitsPerMetre);
                var why = Refusal(p, footRadius, points, surfaces, field);
                if (why != null)
                {
                    built.Refused++;
                    built.RefusedWhy[why] = built.RefusedWhy.TryGetValue(why, out int had) ? had + 1 : 1;
                    continue;
                }
                AddCopy(input, donor, m, meshes);
                built.Placed++;
                built.PlantTriangles += donor.Triangles;
                placedBases.Add(p);
                float hm = donor.HeightMetres * scale;
                placedLights.Add(new CrystalLight
                {
                    Position = p + Vector3.up * Mathf.Clamp(hm * .35f, .3f, 1.4f) * UnitsPerMetre,
                    Radius = Mathf.Clamp(2.6f + 1f * hm, 3f, 6.5f) * UnitsPerMetre,
                    Colour = donor.Glow,
                    Ours = true,
                    Weight = LightWeight(hm, field, p),
                });
            }
            foreach (var kv in meshes)
            {
                var pm = kv.Value;
                pm.Weights = new Vector4[pm.Vertices.Count];
                Foliage.FoliageRules.Weights(pm.Vertices, pm.Triangles, Foliage.FoliageKind.Frond, 1f, pm.Weights);
                built.Plants.Add(pm);
            }
            built.Plants.Sort((a, b) => a.MaterialIndex.CompareTo(b.MaterialIndex));
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static void AddCopy(Inputs input, Cluster donor, Matrix4x4 m, Dictionary<int, PlantMesh> meshes)
        {
            foreach (var part in donor.Parts)
            {
                var src = input.Sources[part.Source];
                if (!meshes.TryGetValue(src.MaterialIndex, out var pm))
                    meshes[src.MaterialIndex] = pm = new PlantMesh { MaterialIndex = src.MaterialIndex, Bounds = new Bounds(m.MultiplyPoint3x4(src.ToWorld.MultiplyPoint3x4(src.Vertices[src.Triangles[part.Tris[0] * 3]])), Vector3.zero) };
                var map = new Dictionary<int, int>();
                var toWorld = m * src.ToWorld;
                bool hasN = src.Normals != null && src.Normals.Length == src.Vertices.Length;
                bool hasUv = src.Uvs != null && src.Uvs.Length == src.Vertices.Length;
                bool hasC = src.Colours != null && src.Colours.Length == src.Vertices.Length;
                foreach (int t in part.Tris)
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = src.Triangles[t * 3 + k];
                        if (!map.TryGetValue(vi, out int ni))
                        {
                            ni = pm.Vertices.Count;
                            map[vi] = ni;
                            var w = toWorld.MultiplyPoint3x4(src.Vertices[vi]);
                            pm.Vertices.Add(w);
                            pm.Bounds.Encapsulate(w);
                            pm.Normals.Add(hasN ? toWorld.MultiplyVector(src.Normals![vi]).normalized : Vector3.up);
                            pm.Uvs.Add(hasUv ? src.Uvs![vi] : Vector2.zero);
                            pm.Colours.Add(hasC ? src.Colours![vi] : new Color(.5f, .5f, .5f, 1f));
                        }
                        pm.Triangles.Add(ni);
                    }
            }
        }

        private static float LightWeight(float heightMetres, Func<float, float, Vector2>? field, Vector3 p)
        {
            float near = 1f;
            if (field != null) near = 1f - .8f * Smooth(8f, 25f, field(p.x, p.z).x / UnitsPerMetre);
            return Mathf.Clamp(heightMetres, .3f, 3f) * near;
        }

        /// <summary>The room's crystal lights: the game's plants (and its tree crystal that hangs within reach of the
        /// ground) and the copies, the strongest <see cref="MaxLights"/> by size and nearness to the walk.</summary>
        private static void ChooseLights(Inputs input, BuiltData built, List<Cluster> clusters, List<CrystalLight> ours)
        {
            var all = new List<CrystalLight>(ours);
            var field = input.Field;
            foreach (var c in clusters)
            {
                var b = c.Base;
                float hm = c.HeightMetres;
                if (hm < .25f) continue;
                if (c.Tree)
                {
                    // a tree's crystal lights the ground only where it hangs low over it
                    if (field == null || (b.y - field(b.x, b.z).y) / UnitsPerMetre > 3f) continue;
                }
                all.Add(new CrystalLight
                {
                    Position = b + Vector3.up * Mathf.Clamp(hm * .35f, .3f, 1.4f) * UnitsPerMetre,
                    Radius = Mathf.Clamp(2.6f + 1f * Mathf.Min(hm, 4f), 3f, 6.5f) * UnitsPerMetre,
                    Colour = c.Glow,
                    Weight = LightWeight(hm, field, b),
                });
            }
            all.Sort((a, b) => b.Weight.CompareTo(a.Weight));
            for (int i = 0; i < all.Count && built.Lights.Count < MaxLights; i++)
            {
                var l = all[i];
                // the crystal's own hue, at full value: the pool takes its colour, the shader its strength
                float m = Mathf.Max(l.Colour.maxColorComponent, 1e-3f);
                l.Colour = new Color(l.Colour.r / m, l.Colour.g / m, l.Colour.b / m, 1f);
                built.Lights.Add(l);
            }
        }

        /// <summary>The surfaces the light falls on (within a light's reach) and all the bark (its grain glows anywhere),
        /// one world-space mesh per material.</summary>
        private static void BuildOverlays(Inputs input, BuiltData built)
        {
            var mats = input.Materials;
            var field = input.Field;
            var byMat = new Dictionary<int, OverlayMesh>();
            bool pools = input.Strengths.x > 0f && built.Lights.Count > 0, wood = input.Strengths.y > 0f;
            int vertices = 0;
            var woodMats = new HashSet<int>();
            foreach (var src in input.Sources)
            {
                int mi = src.MaterialIndex;
                if (mi < 0 || mi >= mats.Length || !IsSurface(src.Kind) || !mats[mi].Opaque) continue;
                bool isWood = wood && IsWood(mats[mi]);
                if (!isWood && !pools) continue;
                OverlayMesh? om = null;
                var map = new Dictionary<int, int>();
                bool hasN = src.Normals != null && src.Normals.Length == src.Vertices.Length;
                bool hasUv = src.Uvs != null && src.Uvs.Length == src.Vertices.Length;
                bool hasC = src.Colours != null && src.Colours.Length == src.Vertices.Length;
                var tris = src.Triangles;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    if (vertices >= MaxOverlayVertices) break;
                    var a = src.ToWorld.MultiplyPoint3x4(src.Vertices[tris[t]]);
                    var b = src.ToWorld.MultiplyPoint3x4(src.Vertices[tris[t + 1]]);
                    var c = src.ToWorld.MultiplyPoint3x4(src.Vertices[tris[t + 2]]);
                    if (!isWood && !NearLight(built.Lights, a, b, c)) continue;
                    if (om == null && !byMat.TryGetValue(mi, out om))
                        byMat[mi] = om = new OverlayMesh { MaterialIndex = mi, Wood = isWood, Bounds = new Bounds(a, Vector3.zero) };
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = tris[t + k];
                        if (!map.TryGetValue(vi, out int ni))
                        {
                            ni = om.Vertices.Count;
                            map[vi] = ni;
                            var w = k == 0 ? a : k == 1 ? b : c;
                            om.Vertices.Add(w);
                            om.Bounds.Encapsulate(w);
                            om.Normals.Add(hasN ? src.ToWorld.MultiplyVector(src.Normals![vi]).normalized : Vector3.up);
                            om.Uvs.Add(hasUv ? src.Uvs![vi] : Vector2.zero);
                            om.Colours.Add(hasC ? src.Colours![vi] : new Color(.5f, .5f, .5f, 1f));
                            float above = field != null ? (w.y - field(w.x, w.z).y) / UnitsPerMetre : 0f;
                            om.Heights.Add(new Vector2(above, 0f));
                            vertices++;
                        }
                        om.Triangles.Add(ni);
                    }
                    built.OverlayTriangles++;
                }
                if (isWood && om != null) woodMats.Add(mi);
            }
            foreach (var kv in byMat) built.Overlays.Add(kv.Value);
            built.Overlays.Sort((x, y) => x.MaterialIndex.CompareTo(y.MaterialIndex));
            built.WoodMats = woodMats.Count;
        }

        private static bool NearLight(List<CrystalLight> lights, Vector3 a, Vector3 b, Vector3 c)
        {
            var centre = (a + b + c) / 3f;
            float size = Mathf.Max((a - centre).magnitude, Mathf.Max((b - centre).magnitude, (c - centre).magnitude));
            foreach (var l in lights)
            {
                float reach = l.Radius + size;
                if ((l.Position - centre).sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        /// <summary>A few slow motes by the brightest plants and faint shafts where the canopy opens over the walk.</summary>
        private static void BuildAir(Inputs input, BuiltData built, SurfaceGrid surfaces)
        {
            float k = Mathf.Clamp(input.Strengths.w, 0f, 3f);
            int lightsWithMotes = Mathf.Min(built.Lights.Count, input.High ? 16 : 8);
            for (int i = 0; i < lightsWithMotes; i++)
            {
                var l = built.Lights[i];
                uint s = FloraRng.SeedAt(l.Position, 7549);
                int count = Mathf.RoundToInt((1.5f + FloraRng.Next(ref s) * 1.5f) * k);
                for (int j = 0; j < count && built.Motes < 64; j++)
                {
                    float a = FloraRng.Next(ref s) * Mathf.PI * 2f, r = (.3f + FloraRng.Next(ref s)) * 1.2f * UnitsPerMetre;
                    var p = l.Position + new Vector3(Mathf.Cos(a) * r, (FloraRng.Next(ref s) * 1.6f - .2f) * UnitsPerMetre, Mathf.Sin(a) * r);
                    built.Air.Add(new AirItem
                    {
                        Position = p, Kind = 0, Seed = FloraRng.Next(ref s),
                        Size = Mathf.Lerp(.05f, .09f, FloraRng.Next(ref s)) * UnitsPerMetre, Colour = l.Colour,
                    });
                    built.Motes++;
                }
            }
            // shafts: walk points whose column is open to the sky, at least 9 m apart, three at most
            var used = new List<Vector3>();
            int stride = Mathf.Max(1, input.WalkPoints.Count / 400);
            for (int i = 0; i < input.WalkPoints.Count && built.Shafts < 3; i += stride)
            {
                var p = input.WalkPoints[i];
                if (surfaces.CoverAbove(p.x, p.z, p.y + 3f * UnitsPerMetre, out _)) continue;
                bool close = false;
                foreach (var q in used) if (HorizontalDistance(p, q) < 9f * UnitsPerMetre) { close = true; break; }
                if (close) continue;
                used.Add(p);
                uint s = FloraRng.SeedAt(p, 8549);
                built.Air.Add(new AirItem
                {
                    Position = p, Kind = 1, Seed = FloraRng.Next(ref s),
                    Size = Mathf.Lerp(1.2f, 2.2f, FloraRng.Next(ref s)) * UnitsPerMetre,
                    Length = Mathf.Lerp(14f, 22f, FloraRng.Next(ref s)) * UnitsPerMetre,
                    Colour = new Color(.62f, .86f, 1f, 1f),
                });
                built.Shafts++;
            }
        }

        /// <summary>The colour the living wood glows: the room's crystal light pulled toward the teal of mcfr04's veins.</summary>
        private static Color WoodColourOf(List<Cluster> clusters, List<CrystalLight> lights)
        {
            Color sum = default; float w = 0f;
            foreach (var l in lights) { sum += l.Colour; w += 1f; }
            var teal = new Color(.32f, .95f, .92f, 1f);
            if (w <= 0f) return teal;
            var c = sum / w;
            float m = Mathf.Max(c.maxColorComponent, 1e-3f);
            c = new Color(c.r / m, c.g / m, c.b / m, 1f);
            return Color.Lerp(c, teal, .5f);
        }

        private static string LogLine(Inputs input, BuiltData b)
        {
            var sb = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;
            sb.Append("ffx flora forest: ").Append(input.Room).Append(": plants ").Append(b.Placed).Append(" added (")
                .Append(b.PlantTriangles).Append(" tris, ").Append(b.Donors).Append(" donor(s) of ").Append(b.GameClusters)
                .Append(" game crystal plant(s); refused ").Append(b.Refused);
            if (b.RefusedWhy.Count > 0)
            {
                sb.Append(" [");
                bool first = true;
                foreach (var kv in b.RefusedWhy) { if (!first) sb.Append(", "); first = false; sb.Append(kv.Key).Append(' ').Append(kv.Value); }
                sb.Append(']');
            }
            int ours = 0;
            foreach (var l in b.Lights) if (l.Ours) ours++;
            sb.Append("), lights ").Append(b.Lights.Count).Append(" (").Append(ours).Append(" ours), wood mats ").Append(b.WoodMats)
                .Append(", light/wood surfaces ").Append(b.Overlays.Count).Append(" mat(s) ").Append(b.OverlayTriangles).Append(" tris, motes ")
                .Append(b.Motes).Append(", shafts ").Append(b.Shafts).Append(", strengths ")
                .Append(input.Strengths.x.ToString("F2", ci)).Append(',').Append(input.Strengths.y.ToString("F2", ci)).Append(',')
                .Append(input.Strengths.z.ToString("F2", ci)).Append(',').Append(input.Strengths.w.ToString("F2", ci));
            return sb.ToString();
        }

        // ---- the GPU side ---------------------------------------------------------------------------------------------

        private static readonly int LightsId = Shader.PropertyToID("_ForestLights");
        private static readonly int LightColoursId = Shader.PropertyToID("_ForestLightColours");
        private static readonly int LightCountId = Shader.PropertyToID("_ForestLightCount");
        private static readonly int ParamsId = Shader.PropertyToID("_ForestParams");
        private static readonly int WoodColourId = Shader.PropertyToID("_ForestWoodColour");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int UvOffsetId = Shader.PropertyToID("_UvOffset");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int EmissivenessId = Shader.PropertyToID("_Emissiveness");
        private static readonly int FogEffectId = Shader.PropertyToID("_FogEffect");
        private static readonly int ShadowReceiveId = Shader.PropertyToID("_ShadowReceive");
        private static readonly int AlphaThresholdId = Shader.PropertyToID("_AlphaThreshold");
        private static readonly int ForestCutId = Shader.PropertyToID("_ForestCut");
        private static readonly int ForestWoodId = Shader.PropertyToID("_ForestWood");

        /// <summary>The share of its light the room keeps away from the pools (the room gets richer, not brighter).</summary>
        internal const float Dim = .9f;
        /// <summary>A pool's light at its crystal (before the strength), and the bark grain's glow.</summary>
        internal const float PoolGain = 1.1f, WoodGain = .4f;

        private sealed class Draw
        {
            public Mesh Mesh = null!;
            public Material Material = null!;
            public Material? Source; // set only when the source material scrolls its UVs (checked once, at build)
            public Bounds WorldBounds;
            public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
        }

        private readonly Shader? _plantShader;
        private readonly Material? _light;
        private readonly Material? _air;
        private readonly List<Draw> _draws = new List<Draw>();
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private readonly List<Material> _materials = new List<Material>();
        private readonly Plane[] _planes = new Plane[6];
        private readonly Vector4[] _lightPos = new Vector4[MaxLights];
        private readonly Vector4[] _lightCol = new Vector4[MaxLights];

        public int Plants { get; private set; }
        public int PlantTriangles { get; private set; }
        public int Lights { get; private set; }
        public int WoodMats { get; private set; }
        public int LastQueued { get; private set; }

        public FloraForest()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            var plant = Resources.Load<Shader>("FloraForestPlant");
            if (plant != null && plant.isSupported) _plantShader = plant;
            var light = Resources.Load<Shader>("FloraForestLight");
            if (light != null && light.isSupported) _light = new Material(light) { name = "FloraForestLight", hideFlags = HideFlags.HideAndDontSave };
            var air = Resources.Load<Shader>("FloraForestAir");
            if (air != null && air.isSupported) _air = new Material(air) { name = "FloraForestAir", hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Main thread: the room's plan as meshes and draws. <paramref name="materials"/> are the room's own.</summary>
        internal void ApplyData(BuiltData? data, IReadOnlyList<Material?> materials, Vector4 strengths)
        {
            Clear();
            if (data == null) return;
            // the plant copies wear the room's plant material on the forest plant shader (the foliage look and sway, and the
            // near-camera dither the other flora have)
            if (_plantShader != null)
                foreach (var pm in data.Plants)
                {
                    var src = pm.MaterialIndex >= 0 && pm.MaterialIndex < materials.Count ? materials[pm.MaterialIndex] : null;
                    if (src == null || pm.Vertices.Count == 0) continue;
                    var mat = new Material(_plantShader) { name = src.name + " (forest copy)", hideFlags = HideFlags.HideAndDontSave };
                    mat.CopyPropertiesFromMaterial(src);
                    mat.shaderKeywords = src.shaderKeywords;
                    mat.renderQueue = src.renderQueue;
                    _materials.Add(mat);
                    var mesh = NewMesh("FloraForest plants " + pm.MaterialIndex, pm.Vertices.Count);
                    mesh.SetVertices(pm.Vertices);
                    mesh.SetNormals(pm.Normals);
                    mesh.SetUVs(0, pm.Uvs);
                    mesh.SetUVs(1, pm.Uvs);
                    mesh.SetColors(pm.Colours);
                    mesh.SetUVs(7, pm.Weights);
                    mesh.SetTriangles(pm.Triangles, 0, false);
                    Finish(mesh, pm.Bounds);
                    _draws.Add(new Draw { Mesh = mesh, Material = mat, Source = Scrolls(src), WorldBounds = Expand(pm.Bounds) });
                    Plants += 1;
                    PlantTriangles += pm.Triangles.Count / 3;
                }
            Plants = data.Placed;
            if (_light != null)
                foreach (var om in data.Overlays)
                {
                    var src = om.MaterialIndex >= 0 && om.MaterialIndex < materials.Count ? materials[om.MaterialIndex] : null;
                    if (src == null || om.Vertices.Count == 0) continue;
                    var mesh = NewMesh("FloraForest light " + om.MaterialIndex, om.Vertices.Count);
                    mesh.SetVertices(om.Vertices);
                    mesh.SetNormals(om.Normals);
                    mesh.SetUVs(0, om.Uvs);
                    mesh.SetUVs(1, om.Heights);
                    mesh.SetColors(om.Colours);
                    mesh.SetTriangles(om.Triangles, 0, false);
                    Finish(mesh, om.Bounds);
                    var d = new Draw { Mesh = mesh, Material = _light, Source = Scrolls(src), WorldBounds = om.Bounds };
                    var b = d.Block;
                    var tex = src.HasProperty(TexId) ? src.GetTexture(TexId) : null;
                    b.SetTexture(TexId, tex != null ? tex : Texture2D.whiteTexture);
                    b.SetVector(MaterialColourId, src.HasProperty(MaterialColourId) ? src.GetVector(MaterialColourId) : Vector4.one);
                    b.SetVector(EmissivenessId, src.HasProperty(EmissivenessId) ? src.GetVector(EmissivenessId) : Vector4.zero);
                    b.SetFloat(FogEffectId, src.IsKeywordEnabled("FFX_FOG") ? (src.HasProperty(FogEffectId) ? src.GetFloat(FogEffectId) : 1f) : 0f);
                    b.SetFloat(ShadowReceiveId, src.HasProperty(ShadowReceiveId) ? src.GetFloat(ShadowReceiveId) : 0f);
                    b.SetFloat(AlphaThresholdId, src.HasProperty(AlphaThresholdId) ? src.GetFloat(AlphaThresholdId) : 0f);
                    b.SetFloat(ForestCutId, src.IsKeywordEnabled("FFX_ALPHA_TEST") ? 1f : 0f);
                    b.SetFloat(ForestWoodId, om.Wood ? 1f : 0f);
                    b.SetVector(UvOffsetId, src.HasProperty(UvOffsetId) && src.IsKeywordEnabled("FFX_UV_SCROLL") ? src.GetVector(UvOffsetId) : Vector4.zero);
                    _draws.Add(d);
                }
            if (_air != null && data.Air.Count > 0)
            {
                int n = data.Air.Count;
                var v = new Vector3[n * 4];
                var uv = new Vector2[n * 4];
                var p = new Vector4[n * 4];
                var c = new Color[n * 4];
                var idx = new int[n * 6];
                var bounds = new Bounds(data.Air[0].Position, Vector3.zero);
                for (int i = 0; i < n; i++)
                {
                    var a = data.Air[i];
                    for (int k = 0; k < 4; k++)
                    {
                        v[i * 4 + k] = a.Position;
                        uv[i * 4 + k] = new Vector2((k & 1) != 0 ? 1f : -1f, (k & 2) != 0 ? 1f : -1f);
                        p[i * 4 + k] = new Vector4(a.Size, a.Seed, a.Kind, a.Length);
                        c[i * 4 + k] = a.Colour;
                    }
                    idx[i * 6] = i * 4; idx[i * 6 + 1] = i * 4 + 2; idx[i * 6 + 2] = i * 4 + 1;
                    idx[i * 6 + 3] = i * 4 + 1; idx[i * 6 + 4] = i * 4 + 2; idx[i * 6 + 5] = i * 4 + 3;
                    bounds.Encapsulate(a.Position);
                    if (a.Kind == 1) bounds.Encapsulate(a.Position + Vector3.up * (a.Length + a.Size));
                }
                var mesh = NewMesh("FloraForest air", v.Length);
                mesh.SetVertices(v);
                mesh.SetUVs(0, uv);
                mesh.SetUVs(1, p);
                mesh.SetColors(c);
                mesh.SetTriangles(idx, 0, false);
                Finish(mesh, bounds);
                _draws.Add(new Draw { Mesh = mesh, Material = _air, WorldBounds = Expand(bounds) });
            }
            // the room's crystal lights, for the light shader (a fixed-size array: the shader loops over the count)
            Lights = Mathf.Min(data.Lights.Count, MaxLights);
            for (int i = 0; i < MaxLights; i++)
            {
                if (i < Lights)
                {
                    var l = data.Lights[i];
                    _lightPos[i] = new Vector4(l.Position.x, l.Position.y, l.Position.z, l.Radius);
                    _lightCol[i] = new Vector4(l.Colour.r, l.Colour.g, l.Colour.b, 1f);
                }
                else { _lightPos[i] = Vector4.zero; _lightCol[i] = Vector4.zero; }
            }
            Shader.SetGlobalVectorArray(LightsId, _lightPos);
            Shader.SetGlobalVectorArray(LightColoursId, _lightCol);
            Shader.SetGlobalFloat(LightCountId, Lights);
            Shader.SetGlobalVector(ParamsId, new Vector4(PoolGain * strengths.x, WoodGain * strengths.y, Mathf.Lerp(1f, Dim, Mathf.Clamp01(strengths.x)), strengths.w));
            Shader.SetGlobalVector(WoodColourId, data.WoodColour);
            WoodMats = data.WoodMats;
        }

        /// <summary>The source material when it scrolls its UVs (the copy follows its offset each frame), else null.</summary>
        private static Material? Scrolls(Material? src) =>
            src != null && src.IsKeywordEnabled("FFX_UV_SCROLL") && src.HasProperty(UvOffsetId) ? src : null;

        private static Bounds Expand(Bounds b) { b.Expand(4f * UnitsPerMetre); return b; } // sway and motes drift

        private Mesh NewMesh(string name, int vertices)
        {
            var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (vertices > 65535) m.indexFormat = IndexFormat.UInt32;
            _meshes.Add(m);
            return m;
        }

        private static void Finish(Mesh m, Bounds b)
        {
            m.bounds = b;
            m.UploadMeshData(true);
        }

        /// <summary>Queues the draws in the camera's view (the copies, the light on the surfaces, then the air).</summary>
        public void QueueDraws(FloraDrawPass pass, Camera camera)
        {
            LastQueued = 0;
            if (_draws.Count == 0) return;
            GeometryUtility.CalculateFrustumPlanes(camera, _planes);
            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                if (!GeometryUtility.TestPlanesAABB(_planes, d.WorldBounds)) continue;
                var src = d.Source;
                if (src != null)
                {
                    if (d.Material == _light) d.Block.SetVector(UvOffsetId, src.GetVector(UvOffsetId));
                    else d.Material.SetVector(UvOffsetId, src.GetVector(UvOffsetId));
                }
                pass.AddMesh(d.Mesh, d.Material, d.Block);
                LastQueued++;
            }
        }

        public void Clear()
        {
            _draws.Clear();
            foreach (var m in _meshes) if (m != null) CoreUtils.Destroy(m);
            _meshes.Clear();
            foreach (var m in _materials) if (m != null) CoreUtils.Destroy(m);
            _materials.Clear();
            Plants = PlantTriangles = Lights = WoodMats = LastQueued = 0;
            Shader.SetGlobalFloat(LightCountId, 0f);
        }

        public void Dispose()
        {
            Clear();
            if (_light != null) CoreUtils.Destroy(_light);
            if (_air != null) CoreUtils.Destroy(_air);
        }
    }
}
