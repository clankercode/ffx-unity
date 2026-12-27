#nullable enable
// FFXU (lane R9, flora): near-camera detail — wildflowers and golden grass seed heads rising out of grassy ground,
// plus small fallen leaves resting on ground & paths beneath tall tree canopies. Dropped on Low quality.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraDetail : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct DetailItem
        {
            public Vector3 Position;
            public float Seed;
            public Vector2 Uv;
            public float Scale;
            public float Kind; // 0 = wildflower, 1 = grass seed head, 2 = fallen leaf
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        /// <summary>The meshes' vertices, by kind (<see cref="WildflowerMesh"/>, <see cref="SeedHeadMesh"/>, <see cref="FallenLeafMesh"/>).</summary>
        internal static readonly int[] Vertices = { 24, 18, 4 };

        /// <summary>How far a piece can be drawn from its place along any axis: its mesh's size and its sway (a fallen leaf's
        /// twitch), in step with <c>DetailVert</c>.</summary>
        internal static float Reach(DetailItem b) => b.Kind < .5f ? b.Scale * (3.4f + 1.3f * PlantCells.Sway)
            : b.Kind < 1.5f ? b.Scale * (4.1f + 1.7f * PlantCells.Sway) : b.Scale * .7f + .5f;
        private static readonly int ItemsId = Shader.PropertyToID("_FloraDetail");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int FogEffectId = Shader.PropertyToID("_FogEffect");
        private static readonly int UseMaskId = Shader.PropertyToID("_UseGreenMask");

        private sealed class GroundGroup
        {
            public Material Source = null!;
            public int FlowerStart, FlowerCount, SeedStart, SeedCount;
            public readonly MaterialPropertyBlock FlowerBlock = new MaterialPropertyBlock();
            public readonly MaterialPropertyBlock SeedBlock = new MaterialPropertyBlock();
        }

        private readonly Material? _material;
        private readonly Mesh _flowerMesh, _seedMesh, _leafMesh;
        private readonly List<GroundGroup> _groups = new List<GroundGroup>();
        private readonly MaterialPropertyBlock _leafBlock = new MaterialPropertyBlock();
        private GraphicsBuffer? _buffer;
        private PlantCells? _cells;
        private int _leafStart, _leafCount;

        public int Flowers { get; private set; }
        public int SeedHeads { get; private set; }
        public int FallenLeaves => _leafCount;
        public int Total => Flowers + SeedHeads + FallenLeaves;
        public float MaxDistance { get; set; } = 175f;

        public FloraDetail()
        {
            var shader = Resources.Load<Shader>("FloraDetail");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
                _material = new Material(shader) { name = "FloraDetail", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            _flowerMesh = WildflowerMesh();
            _seedMesh = SeedHeadMesh();
            _leafMesh = FallenLeafMesh();
        }

        public void Build(IReadOnlyList<FoliageGrass.Ground> ground, IReadOnlyList<ClassicLibrary.Part> allParts,
            IReadOnlyList<Vector3> treeCanopies, Func<Vector3, bool>? onGround, float? waterLevel, FloraBiome biome = FloraBiome.Forest)
        {
            Clear();
            var all = new List<DetailItem>();
            bool field = biome == FloraBiome.Field;

            // 1. Wildflowers & golden grass seed heads on grassy ground
            if (ground != null && ground.Count > 0)
            {
                var meshes = new Dictionary<Mesh, (Vector3[] V, Vector3[] N, Vector2[] Uv0, Vector2[] Uv1, Color[] C)>();
                var byMat = new Dictionary<Material, (List<DetailItem> Flowers, List<DetailItem> Seeds)>();
                var order = new List<Material>();
                float totalArea = 0f;
                var sources = new List<(FoliageGrass.Ground G, Vector3[] V, Vector3[] N, Vector2[] Uv, Color[] C, int[] Tris, Matrix4x4 M)>();
                for (int i = 0; i < ground.Count; i++)
                {
                    var g = ground[i];
                    if (g.Renderer == null || g.Mesh == null || g.Material == null || g.GreenShare < 0) continue;
                    if (!g.Mesh.isReadable || g.Submesh < 0 || g.Submesh >= g.Mesh.subMeshCount) continue;
                    if (!meshes.TryGetValue(g.Mesh, out var d))
                        meshes[g.Mesh] = d = (g.Mesh.vertices, g.Mesh.normals, g.Mesh.uv, g.Mesh.uv2, g.Mesh.colors);
                    bool uv1 = g.Material.IsKeywordEnabled("FFX_UV1");
                    var uvs = uv1 && d.Uv1.Length == d.V.Length ? d.Uv1 : d.Uv0;
                    var tris = g.Mesh.GetTriangles(g.Submesh);
                    var m = g.Renderer.localToWorldMatrix;
                    totalArea += field && onGround != null
                        ? OnGroundUpArea(d.V, tris, d.N, m, onGround)
                        : FoliageGrass.UpArea(d.V, tris, d.N, m);
                    sources.Add((g, d.V, d.N, uvs, d.C, tris, m));
                }
                float maxDensity = field ? 9.0f : 3.8f;
                float budget = field ? 7500f : 3200f;
                float density = totalArea > 0f ? Mathf.Min(maxDensity, budget / totalArea) : 0f;
                foreach (var s in sources)
                {
                    if (!byMat.TryGetValue(s.G.Material, out var lists))
                    {
                        lists = (new List<DetailItem>(), new List<DetailItem>());
                        byMat[s.G.Material] = lists;
                        order.Add(s.G.Material);
                    }
                    int fb = lists.Flowers.Count, sb = lists.Seeds.Count;
                    ScatterGrassDetails(s.V, s.Uv, s.C, s.N, s.Tris, s.M, density, lists.Flowers, lists.Seeds, field);
                    if (onGround != null)
                    {
                        int ft = lists.Flowers.Count - fb, st = lists.Seeds.Count - sb;
                        int fk = KeepGround(lists.Flowers, fb, onGround), sk = KeepGround(lists.Seeds, sb, onGround);
                        if (ft + st > 0 && fk + sk < (ft + st) * .4f)
                        {
                            lists.Flowers.RemoveRange(fb, lists.Flowers.Count - fb);
                            lists.Seeds.RemoveRange(sb, lists.Seeds.Count - sb);
                        }
                    }
                }
                foreach (var mat in order)
                {
                    var (fl, sd) = byMat[mat];
                    if (fl.Count == 0 && sd.Count == 0) continue;
                    var g = new GroundGroup { Source = mat };
                    g.FlowerStart = all.Count; g.FlowerCount = fl.Count; all.AddRange(fl);
                    g.SeedStart = all.Count; g.SeedCount = sd.Count; all.AddRange(sd);
                    Flowers += fl.Count; SeedHeads += sd.Count;
                    _groups.Add(g);
                }
            }

            // 2. Fallen leaves on ground & paths beneath tall tree canopies
            _leafStart = all.Count;
            if (treeCanopies != null && treeCanopies.Count > 0 && allParts != null)
            {
                var leaves = new List<DetailItem>();
                ScatterFallenLeaves(allParts, treeCanopies, onGround, waterLevel, leaves, 2400);
                _leafCount = leaves.Count;
                all.AddRange(leaves);
            }

            if (all.Count > 0 && _material != null)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, all.Count, Stride) { name = "FloraDetail" };
                _buffer.SetData(all);
            }
        }

        internal struct ExtractedLeafPart
        {
            public Vector3[] Verts;
            public Vector3[] Norms;
            public Color[] Cols;
            public List<(int[] Tris, Vector4 MatCol, int MatIdx)> OpaqueSubmeshes;
            public Matrix4x4 ToWorld;
        }

        internal sealed class BuiltData
        {
            public readonly List<DetailItem> AllItems = new List<DetailItem>();
            public readonly List<(int MaterialIndex, int FlowerStart, int FlowerCount, int SeedStart, int SeedCount)> Groups = new();
            public int Flowers, SeedHeads, LeafStart, LeafCount;
            public readonly PlantCells Cells = new PlantCells();
        }

        /// <summary>Lane B83/B179: thread-safe worker computation of wildflowers, seed heads, and fallen leaves.</summary>
        internal static BuiltData ComputeData(
            IReadOnlyList<FoliageGrass.ExtractedGround> groundSources,
            IReadOnlyList<ExtractedLeafPart> leafParts,
            IReadOnlyList<Vector3> treeCanopies,
            Func<Vector3, bool>? onGround,
            float? waterLevel,
            HashSet<int>? skipPlantMatIndices,
            FloraBiome biome = FloraBiome.Forest)
        {
            var result = new BuiltData();
            bool openField = biome == FloraBiome.Field;
            if (groundSources != null && groundSources.Count > 0)
            {
                var byMat = new Dictionary<int, (List<DetailItem> Flowers, List<DetailItem> Seeds)>();
                var order = new List<int>();
                float totalArea = 0f;
                for (int i = 0; i < groundSources.Count; i++)
                {
                    var s = groundSources[i];
                    totalArea += openField && onGround != null
                        ? OnGroundUpArea(s.Vertices, s.Triangles, s.Normals, s.LocalToWorld, onGround)
                        : FoliageGrass.UpArea(s.Vertices, s.Triangles, s.Normals, s.LocalToWorld);
                }
                float maxDensity = openField ? 9.0f : 3.8f;
                float budget = openField ? 7500f : 3200f;
                float density = totalArea > 0f ? Mathf.Min(maxDensity, budget / totalArea) : 0f;
                for (int i = 0; i < groundSources.Count; i++)
                {
                    var s = groundSources[i];
                    if (!byMat.TryGetValue(s.MaterialIndex, out var lists))
                    {
                        lists = (new List<DetailItem>(), new List<DetailItem>());
                        byMat[s.MaterialIndex] = lists;
                        order.Add(s.MaterialIndex);
                    }
                    int fb = lists.Flowers.Count, sb = lists.Seeds.Count;
                    ScatterGrassDetails(s.Vertices, s.Uvs, s.Colours, s.Normals, s.Triangles, s.LocalToWorld, density, lists.Flowers, lists.Seeds, openField);
                    if (onGround != null)
                    {
                        int ft = lists.Flowers.Count - fb, st = lists.Seeds.Count - sb;
                        int fk = KeepGround(lists.Flowers, fb, onGround), sk = KeepGround(lists.Seeds, sb, onGround);
                        if (ft + st > 0 && fk + sk < (ft + st) * .4f)
                        {
                            lists.Flowers.RemoveRange(fb, lists.Flowers.Count - fb);
                            lists.Seeds.RemoveRange(sb, lists.Seeds.Count - sb);
                        }
                    }
                }
                foreach (int matIdx in order)
                {
                    var (fl, sd) = byMat[matIdx];
                    if (fl.Count == 0 && sd.Count == 0) continue;
                    int fStart = result.AllItems.Count; result.AllItems.AddRange(fl);
                    int sStart = result.AllItems.Count; result.AllItems.AddRange(sd);
                    result.Flowers += fl.Count; result.SeedHeads += sd.Count;
                    result.Groups.Add((matIdx, fStart, fl.Count, sStart, sd.Count));
                    result.Cells.Add(result.AllItems, fStart, fl.Count, Vertices[0], b => b.Position, Reach);
                    result.Cells.Add(result.AllItems, sStart, sd.Count, Vertices[1], b => b.Position, Reach);
                }
            }

            result.LeafStart = result.AllItems.Count;
            if (treeCanopies != null && treeCanopies.Count > 0 && leafParts != null && leafParts.Count > 0)
            {
                var leaves = new List<DetailItem>();
                ScatterFallenLeavesExtracted(leafParts, treeCanopies, onGround, waterLevel, skipPlantMatIndices, leaves, 2400);
                result.LeafCount = leaves.Count;
                result.AllItems.AddRange(leaves);
                result.Cells.Add(result.AllItems, result.LeafStart, result.LeafCount, Vertices[2], b => b.Position, Reach);
            }
            return result;
        }

        private static void ScatterFallenLeavesExtracted(
            IReadOnlyList<ExtractedLeafPart> parts, IReadOnlyList<Vector3> canopies,
            Func<Vector3, bool>? onGround, float? waterLevel, HashSet<int>? skipPlantMatIndices,
            List<DetailItem> output, int maxLeaves)
        {
            const float cell = 30f;
            var dropCells = new HashSet<(int, int)>();
            for (int i = 0; i < canopies.Count; i++)
            {
                int cx = Mathf.FloorToInt(canopies[i].x / cell), cz = Mathf.FloorToInt(canopies[i].z / cell);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        dropCells.Add((cx + dx, cz + dz));
            }
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            for (int pi = 0; pi < parts.Count && output.Count < maxLeaves; pi++)
            {
                var p = parts[pi];
                var verts = p.Verts;
                var norms = p.Norms;
                var cols = p.Cols;
                bool hasNorm = norms != null && norms.Length == verts.Length;
                bool hasCol = cols != null && cols.Length == verts.Length;
                var toWorld = p.ToWorld;
                var nm = toWorld.inverse.transpose;
                for (int si = 0; si < p.OpaqueSubmeshes.Count && output.Count < maxLeaves; si++)
                {
                    var sub = p.OpaqueSubmeshes[si];
                    if (skipPlantMatIndices != null && skipPlantMatIndices.Contains(sub.MatIdx)) continue;
                    var tris = sub.Tris;
                    var matCol = sub.MatCol;
                    for (int t = 0; t + 2 < tris.Length && output.Count < maxLeaves; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        var a = toWorld.MultiplyPoint3x4(verts[i0]);
                        var b = toWorld.MultiplyPoint3x4(verts[i1]);
                        var c = toWorld.MultiplyPoint3x4(verts[i2]);
                        var centre = (a + b + c) * (1f / 3f);
                        if (waterLevel is { } wl && centre.y < wl + 1.5f) continue;
                        if (!dropCells.Contains((Mathf.FloorToInt(centre.x / cell), Mathf.FloorToInt(centre.z / cell)))) continue;
                        var cross = Vector3.Cross(b - a, c - a);
                        float len = cross.magnitude;
                        if (len < 1e-6f) continue;
                        var n = cross / len;
                        if (hasNorm)
                        {
                            var vn = nm.MultiplyVector(norms![i0] + norms[i1] + norms[i2]);
                            if (Vector3.Dot(vn, n) < 0f) n = -n;
                        }
                        else if (toWorld.determinant < 0f) n = -n;
                        if (n.y < .72f) continue;
                        float area = len * .5f * invUnit2;
                        uint state = FloraRng.SeedAt(centre, t + 773);
                        float expected = area * 2.2f;
                        int count = (int)expected;
                        if (FloraRng.Next(ref state) < expected - count) count++;
                        for (int k = 0; k < count && output.Count < maxLeaves; k++)
                        {
                            float r1 = Mathf.Sqrt(FloraRng.Next(ref state)), r2 = FloraRng.Next(ref state);
                            float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                            var pos = a * wa + b * wb + c * wc;
                            if (onGround != null && !onGround(pos)) continue;
                            pos.y += .14f;
                            Vector4 vc = hasCol ? (Vector4)(cols![i0] * wa + cols[i1] * wb + cols[i2] * wc) : Vector4.one;
                            output.Add(new DetailItem
                            {
                                Position = pos,
                                Seed = FloraRng.Next(ref state),
                                Uv = Vector2.zero,
                                Scale = Mathf.Lerp(.75f, 1.35f, FloraRng.Next(ref state)),
                                Kind = 2f,
                                Colour = new Vector4(vc.x * matCol.x, vc.y * matCol.y, vc.z * matCol.z, 1f),
                            });
                        }
                    }
                }
            }
        }

        /// <summary>Lane B83: main-thread GPU buffer upload of precomputed detail items.</summary>
        internal void ApplyData(BuiltData? data, IReadOnlyList<Material> materials)
        {
            Clear();
            if (data == null || data.AllItems.Count == 0) return;
            for (int i = 0; i < data.Groups.Count; i++)
            {
                var g = data.Groups[i];
                if (g.MaterialIndex < 0 || g.MaterialIndex >= materials.Count || materials[g.MaterialIndex] == null) continue;
                _groups.Add(new GroundGroup
                {
                    Source = materials[g.MaterialIndex],
                    FlowerStart = g.FlowerStart,
                    FlowerCount = g.FlowerCount,
                    SeedStart = g.SeedStart,
                    SeedCount = g.SeedCount,
                });
            }
            Flowers = data.Flowers;
            SeedHeads = data.SeedHeads;
            _leafStart = data.LeafStart;
            _leafCount = data.LeafCount;
            _cells = data.Cells;
            if (_material != null)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.AllItems.Count, Stride) { name = "FloraDetail" };
                _buffer.SetData(data.AllItems);
            }
        }

        private static int KeepGround(List<DetailItem> list, int before, Func<Vector3, bool> onGround)
        {
            int kept = before;
            for (int i = before; i < list.Count; i++)
                if (onGround(list[i].Position)) list[kept++] = list[i];
            list.RemoveRange(kept, list.Count - kept);
            return kept - before;
        }

        private static float OnGroundUpArea(Vector3[] vertices, int[] triangles, Vector3[] normals, Matrix4x4 localToWorld, Func<Vector3, bool> onGround)
        {
            float area = 0f;
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var nm = localToWorld.inverse.transpose;
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
                var a = localToWorld.MultiplyPoint3x4(vertices[i0]);
                var b = localToWorld.MultiplyPoint3x4(vertices[i1]);
                var c = localToWorld.MultiplyPoint3x4(vertices[i2]);
                var cross = Vector3.Cross(b - a, c - a);
                float len = cross.magnitude;
                if (len < 1e-8f) continue;
                var n = cross / len;
                if (hasNorm)
                {
                    var vn = nm.MultiplyVector(normals[i0] + normals[i1] + normals[i2]);
                    if (Vector3.Dot(vn, n) < 0f) n = -n;
                }
                else if (localToWorld.determinant < 0f) n = -n;
                if (n.y <= FoliageGrass.UpFacing) continue;
                var centre = (a + b + c) * (1f / 3f);
                if (onGround(centre) || onGround(a) || onGround(b) || onGround(c))
                    area += len * .5f * invUnit2;
            }
            return area;
        }

        private static void ScatterGrassDetails(Vector3[] vertices, Vector2[] uvs, Color[] colours, Vector3[] normals,
            int[] triangles, Matrix4x4 localToWorld, float density, List<DetailItem> flowers, List<DetailItem> seeds,
            bool openField = false)
        {
            if (density <= 0f) return;
            bool hasUv = uvs != null && uvs.Length == vertices.Length;
            bool hasCol = colours != null && colours.Length == vertices.Length;
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var nm = localToWorld.inverse.transpose;
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
                var a = localToWorld.MultiplyPoint3x4(vertices[i0]);
                var b = localToWorld.MultiplyPoint3x4(vertices[i1]);
                var c = localToWorld.MultiplyPoint3x4(vertices[i2]);
                var cross = Vector3.Cross(b - a, c - a);
                float len = cross.magnitude;
                if (len < 1e-8f) continue;
                var n = cross / len;
                if (hasNorm)
                {
                    var vn = nm.MultiplyVector(normals[i0] + normals[i1] + normals[i2]);
                    if (Vector3.Dot(vn, n) < 0f) n = -n;
                }
                else if (localToWorld.determinant < 0f) n = -n;
                if (n.y <= FoliageGrass.UpFacing) continue;
                float area = len * .5f * invUnit2;
                var centre = (a + b + c) * (1f / 3f);
                uint state = FloraRng.SeedAt(centre, t + 503);
                float expected = area * density;
                int count = (int)expected;
                if (FloraRng.Next(ref state) < expected - count) count++;
                for (int k = 0; k < count; k++)
                {
                    float r1 = Mathf.Sqrt(FloraRng.Next(ref state)), r2 = FloraRng.Next(ref state);
                    float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                    var pos = a * wa + b * wb + c * wc;
                    float seed = FloraRng.Next(ref state);
                    float patch = FloraRng.PatchNoise(pos.x, pos.z, .035f, 89);
                    // wildflowers grow in scattered little clusters; golden seed heads thread through the grass
                    bool isFlower = openField
                        ? (patch > .36f && FloraRng.Next(ref state) < .56f)
                        : (patch > .48f && FloraRng.Next(ref state) < .52f);
                    float scale = openField
                        ? (isFlower ? Mathf.Lerp(.85f, 1.42f, FloraRng.Next(ref state))
                                    : Mathf.Lerp(.88f, 1.38f, FloraRng.Next(ref state)))
                        : (isFlower ? Mathf.Lerp(.55f, .92f, FloraRng.Next(ref state))
                                    : Mathf.Lerp(.68f, 1.05f, FloraRng.Next(ref state)));
                    var item = new DetailItem
                    {
                        Position = pos,
                        Seed = seed,
                        Uv = hasUv ? uvs[i0] * wa + uvs[i1] * wb + uvs[i2] * wc : Vector2.zero,
                        Scale = scale,
                        Kind = isFlower ? 0f : 1f,
                        Colour = hasCol ? (Vector4)(colours[i0] * wa + colours[i1] * wb + colours[i2] * wc) : Vector4.one,
                    };
                    if (isFlower) flowers.Add(item); else seeds.Add(item);
                }
            }
        }

        private static void ScatterFallenLeaves(IReadOnlyList<ClassicLibrary.Part> parts, IReadOnlyList<Vector3> canopies,
            Func<Vector3, bool>? onGround, float? waterLevel, List<DetailItem> output, int maxLeaves)
        {
            // coarse 2D cell map of tree canopy drop zones (within ~55 world units = 5.5 m)
            const float cell = 30f;
            var dropCells = new HashSet<(int, int)>();
            for (int i = 0; i < canopies.Count; i++)
            {
                int cx = Mathf.FloorToInt(canopies[i].x / cell), cz = Mathf.FloorToInt(canopies[i].z / cell);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        dropCells.Add((cx + dx, cz + dz));
            }
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            foreach (var p in parts)
            {
                if (output.Count >= maxLeaves) break;
                var r = p.Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || p.Mesh == null || !p.Mesh.isReadable) continue;
                var shared = r.sharedMaterials;
                Vector3[]? verts = null, norms = null;
                Color[]? cols = null;
                var toWorld = r.localToWorldMatrix;
                var nm = toWorld.inverse.transpose;
                for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length && output.Count < maxLeaves; s++)
                {
                    var m = shared[s];
                    if (m == null || m.shader == null) continue;
                    string sn = m.shader.name;
                    if (sn != "FFXU/Classic/Map" && sn != "FFXU/Flora/MossMap" && sn != "FFXU/Flora/LakeMap") continue;
                    if (m.IsKeywordEnabled("FFX_ALPHA_TEST") || m.GetFloat("_DstBlend") > .5f || m.GetFloat("_ZWrite") < .5f) continue;
                    verts ??= p.Mesh.vertices;
                    norms ??= p.Mesh.normals;
                    cols ??= p.Mesh.colors;
                    bool hasNorm = norms != null && norms.Length == verts.Length;
                    bool hasCol = cols != null && cols.Length == verts.Length;
                    var tris = p.Mesh.GetTriangles(s);
                    var matCol = m.HasProperty("_MaterialColour") ? m.GetVector("_MaterialColour") : Vector4.one;
                    for (int t = 0; t + 2 < tris.Length && output.Count < maxLeaves; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        var a = toWorld.MultiplyPoint3x4(verts[i0]);
                        var b = toWorld.MultiplyPoint3x4(verts[i1]);
                        var c = toWorld.MultiplyPoint3x4(verts[i2]);
                        var centre = (a + b + c) * (1f / 3f);
                        if (waterLevel is { } wl && centre.y < wl + 1.5f) continue;
                        if (!dropCells.Contains((Mathf.FloorToInt(centre.x / cell), Mathf.FloorToInt(centre.z / cell)))) continue;
                        var cross = Vector3.Cross(b - a, c - a);
                        float len = cross.magnitude;
                        if (len < 1e-6f) continue;
                        var n = cross / len;
                        if (hasNorm)
                        {
                            var vn = nm.MultiplyVector(norms[i0] + norms[i1] + norms[i2]);
                            if (Vector3.Dot(vn, n) < 0f) n = -n;
                        }
                        else if (toWorld.determinant < 0f) n = -n;
                        if (n.y < .72f) continue;
                        float area = len * .5f * invUnit2;
                        uint state = FloraRng.SeedAt(centre, t + 773);
                        float expected = area * 2.2f;
                        int count = (int)expected;
                        if (FloraRng.Next(ref state) < expected - count) count++;
                        for (int k = 0; k < count && output.Count < maxLeaves; k++)
                        {
                            float r1 = Mathf.Sqrt(FloraRng.Next(ref state)), r2 = FloraRng.Next(ref state);
                            float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                            var pos = a * wa + b * wb + c * wc;
                            if (onGround != null && !onGround(pos)) continue;
                            // lift slightly above ground plane to avoid z-fighting
                            pos.y += .14f;
                            Vector4 vc = hasCol ? (Vector4)(cols[i0] * wa + cols[i1] * wb + cols[i2] * wc) : Vector4.one;
                            output.Add(new DetailItem
                            {
                                Position = pos,
                                Seed = FloraRng.Next(ref state),
                                Uv = Vector2.zero,
                                Scale = Mathf.Lerp(.75f, 1.35f, FloraRng.Next(ref state)),
                                Kind = 2f,
                                Colour = new Vector4(vc.x * matCol.x, vc.y * matCol.y, vc.z * matCol.z, 1f),
                            });
                        }
                    }
                }
            }
        }

        public void QueueDraws(FloraDrawPass pass)
        {
            if (_buffer == null || _material == null || Total == 0) return;
            float far = Mathf.Max(MaxDistance, 1f);
            foreach (var g in _groups)
            {
                if (g.Source == null) continue;
                if (g.FlowerCount > 0)
                {
                    SetupGroundBlock(g.FlowerBlock, g.Source);
                    pass.Add(_flowerMesh, _material, _cells, g.FlowerStart, g.FlowerCount, far, g.FlowerBlock);
                }
                if (g.SeedCount > 0)
                {
                    SetupGroundBlock(g.SeedBlock, g.Source);
                    pass.Add(_seedMesh, _material, _cells, g.SeedStart, g.SeedCount, far, g.SeedBlock);
                }
            }
            if (_leafCount > 0)
            {
                _leafBlock.SetBuffer(ItemsId, _buffer);
                _leafBlock.SetFloat(MaxDistId, far);
                _leafBlock.SetTexture(TexId, Texture2D.whiteTexture);
                _leafBlock.SetVector(MaterialColourId, Vector4.one);
                _leafBlock.SetFloat(FogEffectId, 1f);
                _leafBlock.SetFloat(UseMaskId, 0f);
                pass.Add(_leafMesh, _material, _cells, _leafStart, _leafCount, far, _leafBlock);
            }
        }

        private void SetupGroundBlock(MaterialPropertyBlock block, Material source)
        {
            block.SetBuffer(ItemsId, _buffer);
            block.SetFloat(MaxDistId, Mathf.Max(MaxDistance, 1f));
            var tex = source.HasProperty(TexId) ? source.GetTexture(TexId) : null;
            block.SetTexture(TexId, tex != null ? tex : Texture2D.whiteTexture);
            block.SetVector(MaterialColourId, source.HasProperty(MaterialColourId) ? source.GetVector(MaterialColourId) : Vector4.one);
            float fog = source.HasProperty(FogEffectId) ? source.GetFloat(FogEffectId) : 1f;
            block.SetFloat(FogEffectId, source.IsKeywordEnabled("FFX_FOG") ? fog : 0f);
            block.SetFloat(UseMaskId, 1f);
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            _groups.Clear();
            Flowers = SeedHeads = _leafCount = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_flowerMesh != null) CoreUtils.Destroy(_flowerMesh);
            if (_seedMesh != null) CoreUtils.Destroy(_seedMesh);
            if (_leafMesh != null) CoreUtils.Destroy(_leafMesh);
        }

        /// <summary>Slender stem + 5-petal tiny blossom head (vertex colour b: 0 stem, 1 petal, 0.5 center).</summary>
        internal static Mesh WildflowerMesh()
        {
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var idx = new List<int>();
            // stem (height 3.2 units)
            verts.Add(new Vector3(-.05f, 0f, 0f)); verts.Add(new Vector3(.05f, 0f, 0f));
            verts.Add(new Vector3(-.03f, 3.2f, 0f)); verts.Add(new Vector3(.03f, 3.2f, 0f));
            cols.Add(new Color(0f, .7f, 0f, 1f)); cols.Add(new Color(0f, .7f, 0f, 1f));
            cols.Add(new Color(1f, 1f, 0f, 1f)); cols.Add(new Color(1f, 1f, 0f, 1f));
            idx.Add(0); idx.Add(2); idx.Add(1); idx.Add(1); idx.Add(2); idx.Add(3);
            // 5 radial petals around top of stem
            const int petals = 5;
            Vector3 top = new Vector3(0f, 3.2f, 0f);
            for (int p = 0; p < petals; p++)
            {
                float a = p * (Mathf.PI * 2f / petals);
                Vector3 dir = new Vector3(Mathf.Cos(a), .18f, Mathf.Sin(a));
                Vector3 right = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
                int b = verts.Count;
                verts.Add(top);
                verts.Add(top + dir * .28f - right * .16f);
                verts.Add(top + dir * .28f + right * .16f);
                verts.Add(top + dir * .52f);
                cols.Add(new Color(1f, .9f, .5f, 1f));
                cols.Add(new Color(1f, 1f, 1f, 1f));
                cols.Add(new Color(1f, 1f, 1f, 1f));
                cols.Add(new Color(1f, 1f, 1f, 1f));
                idx.Add(b); idx.Add(b + 1); idx.Add(b + 2);
                idx.Add(b + 1); idx.Add(b + 3); idx.Add(b + 2);
            }
            var mesh = new Mesh { name = "FloraWildflower", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>Delicate slender grass stalk with 3 tiny staggered seed spikelets (never a chunky diamond).</summary>
        internal static Mesh SeedHeadMesh()
        {
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var idx = new List<int>();
            // slender curved stem (height 3.9 units)
            verts.Add(new Vector3(-.03f, 0f, 0f)); verts.Add(new Vector3(.03f, 0f, 0f));
            verts.Add(new Vector3(-.022f, 2.2f, .10f)); verts.Add(new Vector3(.022f, 2.2f, .10f));
            verts.Add(new Vector3(-.015f, 3.9f, .32f)); verts.Add(new Vector3(.015f, 3.9f, .32f));
            cols.Add(new Color(0f, .65f, 0f, 1f)); cols.Add(new Color(0f, .65f, 0f, 1f));
            cols.Add(new Color(.55f, .85f, 0f, 1f)); cols.Add(new Color(.55f, .85f, 0f, 1f));
            cols.Add(new Color(.95f, 1f, .6f, 1f)); cols.Add(new Color(.95f, 1f, .6f, 1f));
            idx.Add(0); idx.Add(2); idx.Add(1); idx.Add(1); idx.Add(2); idx.Add(3);
            idx.Add(2); idx.Add(4); idx.Add(3); idx.Add(3); idx.Add(4); idx.Add(5);
            // 3 tiny slender staggered spikelets along the upper third
            (float y, float z, float xOff, float len)[] spikes =
            {
                (2.75f, .16f, -.07f, .42f),
                (3.15f, .22f,  .07f, .44f),
                (3.55f, .28f, -.02f, .48f),
            };
            foreach (var sp in spikes)
            {
                int b = verts.Count;
                verts.Add(new Vector3(0f, sp.y, sp.z));
                verts.Add(new Vector3(sp.xOff - .045f, sp.y + sp.len * .55f, sp.z + .05f));
                verts.Add(new Vector3(sp.xOff + .045f, sp.y + sp.len * .55f, sp.z + .05f));
                verts.Add(new Vector3(sp.xOff * 1.4f, sp.y + sp.len, sp.z + .12f));
                cols.Add(new Color(.75f, .80f, 1f, 1f));
                cols.Add(new Color(.88f, .95f, 1f, 1f));
                cols.Add(new Color(.88f, .95f, 1f, 1f));
                cols.Add(new Color(1f, 1.0f, 1f, 1f));
                idx.Add(b); idx.Add(b + 1); idx.Add(b + 2);
                idx.Add(b + 1); idx.Add(b + 3); idx.Add(b + 2);
            }
            var mesh = new Mesh { name = "FloraSeedHead", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>Small gently cupped fallen leaf resting flat on the ground.</summary>
        internal static Mesh FallenLeafMesh()
        {
            var verts = new Vector3[]
            {
                new Vector3(0f, .02f, -.55f),
                new Vector3(-.32f, .09f, 0f),
                new Vector3(.32f, .09f, 0f),
                new Vector3(0f, .14f, .60f),
            };
            var cols = new Color[]
            {
                new Color(.2f, .85f, 1f, 1f), new Color(.6f, 1f, 1f, 1f),
                new Color(.6f, 1f, 1f, 1f), new Color(1f, 1.05f, 1f, 1f),
            };
            var idx = new int[] { 0, 1, 2, 1, 3, 2 };
            var mesh = new Mesh { name = "FloraFallenLeaf", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
