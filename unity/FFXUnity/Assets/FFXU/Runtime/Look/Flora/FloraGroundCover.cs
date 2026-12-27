#nullable enable
// FFXU (lane R9, flora): generated ground cover — small woodland ferns and low clover/leafy rosettes scattered into
// the room's grassy ground, denser along path edges and beside walls/rocks. Original procedural meshes and shader.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraGroundCover : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Item
        {
            public Vector3 Position;
            public float Seed;
            public Vector2 Uv;
            public float Scale;
            public float Kind; // 0 = small fern rosette, 1 = clover/leafy ground cover, 2 = tall field grass tuft
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        /// <summary>The meshes' vertices, by kind (<see cref="SmallFernMesh"/>, <see cref="CloverMesh"/>, <see cref="FieldTuftMesh"/>).</summary>
        internal static readonly int[] Vertices = { 60, 12, 63 };

        /// <summary>How far a plant can be drawn from its place along any axis: its mesh's size and its sway, in step with
        /// <c>CoverVert</c>.</summary>
        internal static float Reach(Item b) =>
            b.Scale * (b.Kind >= 1.5f ? 5.1f + 1.1f * PlantCells.Sway : b.Kind < .5f ? 2.8f + .6f * PlantCells.Sway : 1.8f + .2f * PlantCells.Sway);
        private static readonly int ItemsId = Shader.PropertyToID("_FloraItems");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int FogEffectId = Shader.PropertyToID("_FogEffect");
        private static readonly int UvOffsetId = Shader.PropertyToID("_UvOffset");
        private static readonly int EmissivenessId = Shader.PropertyToID("_Emissiveness");
        private static readonly int AtlasId = Shader.PropertyToID("_FloraAtlas");

        private sealed class Group
        {
            public Material Source = null!;
            public int FernStart, FernCount, CloverStart, CloverCount, TuftStart, TuftCount;
            public readonly MaterialPropertyBlock FernBlock = new MaterialPropertyBlock();
            public readonly MaterialPropertyBlock CloverBlock = new MaterialPropertyBlock();
            public readonly MaterialPropertyBlock TuftBlock = new MaterialPropertyBlock();
        }

        private readonly Material? _material;
        private readonly Mesh _fernMesh, _cloverMesh, _tuftMesh;
        private bool _atlasBound;
        private readonly List<Group> _groups = new List<Group>();
        private GraphicsBuffer? _buffer;
        private PlantCells? _cells;

        public int Ferns { get; private set; }
        public int Clovers { get; private set; }
        public int TallTufts { get; private set; }
        public int Total => Ferns + Clovers + TallTufts;
        public float MaxDistance { get; set; } = 300f;
        public int MaxItems { get; set; } = 14000;

        public FloraGroundCover()
        {
            var shader = Resources.Load<Shader>("FloraCover");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
            {
                _material = new Material(shader) { name = "FloraCover", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            }
            _fernMesh = SmallFernMesh();
            _cloverMesh = CloverMesh();
            _tuftMesh = FieldTuftMesh();
        }

        private void EnsureAtlas()
        {
            if (_atlasBound || _material == null) return;
            _material.SetTexture(AtlasId, FloraTextures.Atlas);
            _atlasBound = true;
        }

        public void Build(IReadOnlyList<FoliageGrass.Ground> ground, float density, Func<Vector3, bool>? onGround, FloraEdgeMap? edges,
            FloraBiome biome = FloraBiome.Forest)
        {
            Clear();
            if (ground == null || ground.Count == 0 || density <= 0f) return;
            bool allowFerns = FloraBiomeRules.AllowsFerns(biome);

            var meshes = new Dictionary<Mesh, (Vector3[] V, Vector3[] N, Vector2[] Uv0, Vector2[] Uv1, Color[] C)>();
            var byMat = new Dictionary<Material, (List<Item> Ferns, List<Item> Clovers, List<Item> Tufts)>();
            var matOrder = new List<Material>();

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
                totalArea += FoliageGrass.UpArea(d.V, tris, d.N, m);
                sources.Add((g, d.V, d.N, uvs, d.C, tris, m));
            }
            if (totalArea > 0f && MaxItems > 0) density = Mathf.Min(density, MaxItems / totalArea);

            foreach (var s in sources)
            {
                if (!byMat.TryGetValue(s.G.Material, out var lists))
                {
                    lists = (new List<Item>(), new List<Item>(), new List<Item>());
                    byMat[s.G.Material] = lists;
                    matOrder.Add(s.G.Material);
                }
                int fBefore = lists.Ferns.Count, cBefore = lists.Clovers.Count, tBefore = lists.Tufts.Count;
                Scatter(s.V, s.Uv, s.C, s.N, s.Tris, s.M, density, edges, lists.Ferns, lists.Clovers, lists.Tufts, allowFerns);
                if (onGround != null)
                {
                    int fTotal = lists.Ferns.Count - fBefore, cTotal = lists.Clovers.Count - cBefore, tTotal = lists.Tufts.Count - tBefore;
                    int fKept = FilterGround(lists.Ferns, fBefore, onGround);
                    int cKept = FilterGround(lists.Clovers, cBefore, onGround);
                    int tKept = FilterGround(lists.Tufts, tBefore, onGround);
                    int total = fTotal + cTotal + tTotal, kept = fKept + cKept + tKept;
                    if (total > 0 && kept < total * .4f)
                    {
                        lists.Ferns.RemoveRange(fBefore, lists.Ferns.Count - fBefore);
                        lists.Clovers.RemoveRange(cBefore, lists.Clovers.Count - cBefore);
                        lists.Tufts.RemoveRange(tBefore, lists.Tufts.Count - tBefore);
                    }
                }
            }

            var all = new List<Item>();
            foreach (var mat in matOrder)
            {
                var (ferns, clovers, tufts) = byMat[mat];
                if (ferns.Count == 0 && clovers.Count == 0 && tufts.Count == 0) continue;
                var g = new Group { Source = mat };
                g.FernStart = all.Count; g.FernCount = ferns.Count;
                all.AddRange(ferns);
                g.CloverStart = all.Count; g.CloverCount = clovers.Count;
                all.AddRange(clovers);
                g.TuftStart = all.Count; g.TuftCount = tufts.Count;
                all.AddRange(tufts);
                Ferns += ferns.Count;
                Clovers += clovers.Count;
                TallTufts += tufts.Count;
                _groups.Add(g);
            }
            if (all.Count > 0 && _material != null)
            {
                EnsureAtlas();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, all.Count, Stride) { name = "FloraGroundCover" };
                _buffer.SetData(all);
            }
        }

        internal sealed class BuiltData
        {
            public readonly List<Item> AllItems = new List<Item>();
            public readonly List<(int MaterialIndex, int FernStart, int FernCount, int CloverStart, int CloverCount, int TuftStart, int TuftCount)> Groups = new();
            public int Ferns, Clovers, TallTufts;
            public readonly PlantCells Cells = new PlantCells();
        }

        /// <summary>Lane B83/B179: thread-safe worker computation of biome-appropriate ground cover over pre-extracted ground submeshes.</summary>
        internal static BuiltData ComputeData(
            IReadOnlyList<FoliageGrass.ExtractedGround> sources, float density, int maxItems,
            Func<Vector3, bool>? onGround, FloraEdgeMap? edges, FloraBiome biome = FloraBiome.Forest)
        {
            var result = new BuiltData();
            if (sources == null || sources.Count == 0 || density <= 0f) return result;
            bool allowFerns = FloraBiomeRules.AllowsFerns(biome);

            float totalArea = 0f;
            for (int i = 0; i < sources.Count; i++)
                totalArea += FoliageGrass.UpArea(sources[i].Vertices, sources[i].Triangles, sources[i].Normals, sources[i].LocalToWorld);
            if (totalArea > 0f && maxItems > 0) density = Mathf.Min(density, maxItems / totalArea);

            var byMat = new Dictionary<int, (List<Item> Ferns, List<Item> Clovers, List<Item> Tufts)>();
            var matOrder = new List<int>();
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                if (!byMat.TryGetValue(s.MaterialIndex, out var lists))
                {
                    lists = (new List<Item>(), new List<Item>(), new List<Item>());
                    byMat[s.MaterialIndex] = lists;
                    matOrder.Add(s.MaterialIndex);
                }
                int fBefore = lists.Ferns.Count, cBefore = lists.Clovers.Count, tBefore = lists.Tufts.Count;
                Scatter(s.Vertices, s.Uvs, s.Colours, s.Normals, s.Triangles, s.LocalToWorld, density, edges,
                    lists.Ferns, lists.Clovers, lists.Tufts, allowFerns);
                if (onGround != null)
                {
                    int fTotal = lists.Ferns.Count - fBefore, cTotal = lists.Clovers.Count - cBefore, tTotal = lists.Tufts.Count - tBefore;
                    int fKept = FilterGround(lists.Ferns, fBefore, onGround);
                    int cKept = FilterGround(lists.Clovers, cBefore, onGround);
                    int tKept = FilterGround(lists.Tufts, tBefore, onGround);
                    int total = fTotal + cTotal + tTotal, kept = fKept + cKept + tKept;
                    if (total > 0 && kept < total * .4f)
                    {
                        lists.Ferns.RemoveRange(fBefore, lists.Ferns.Count - fBefore);
                        lists.Clovers.RemoveRange(cBefore, lists.Clovers.Count - cBefore);
                        lists.Tufts.RemoveRange(tBefore, lists.Tufts.Count - tBefore);
                    }
                }
            }

            foreach (int matIdx in matOrder)
            {
                var (ferns, clovers, tufts) = byMat[matIdx];
                if (ferns.Count == 0 && clovers.Count == 0 && tufts.Count == 0) continue;
                int fStart = result.AllItems.Count;
                result.AllItems.AddRange(ferns);
                int cStart = result.AllItems.Count;
                result.AllItems.AddRange(clovers);
                int tStart = result.AllItems.Count;
                result.AllItems.AddRange(tufts);
                result.Ferns += ferns.Count;
                result.Clovers += clovers.Count;
                result.TallTufts += tufts.Count;
                result.Groups.Add((matIdx, fStart, ferns.Count, cStart, clovers.Count, tStart, tufts.Count));
                result.Cells.Add(result.AllItems, fStart, ferns.Count, Vertices[0], b => b.Position, Reach);
                result.Cells.Add(result.AllItems, cStart, clovers.Count, Vertices[1], b => b.Position, Reach);
                result.Cells.Add(result.AllItems, tStart, tufts.Count, Vertices[2], b => b.Position, Reach);
            }
            return result;
        }

        /// <summary>Lane B83: main-thread GPU buffer upload of precomputed ground cover.</summary>
        internal void ApplyData(BuiltData? data, IReadOnlyList<Material> materials)
        {
            Clear();
            if (data == null || data.AllItems.Count == 0) return;
            for (int i = 0; i < data.Groups.Count; i++)
            {
                var g = data.Groups[i];
                if (g.MaterialIndex < 0 || g.MaterialIndex >= materials.Count || materials[g.MaterialIndex] == null) continue;
                _groups.Add(new Group
                {
                    Source = materials[g.MaterialIndex],
                    FernStart = g.FernStart,
                    FernCount = g.FernCount,
                    CloverStart = g.CloverStart,
                    CloverCount = g.CloverCount,
                    TuftStart = g.TuftStart,
                    TuftCount = g.TuftCount,
                });
            }
            Ferns = data.Ferns;
            Clovers = data.Clovers;
            TallTufts = data.TallTufts;
            _cells = data.Cells;
            if (_material != null)
            {
                EnsureAtlas();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.AllItems.Count, Stride) { name = "FloraGroundCover" };
                _buffer.SetData(data.AllItems);
            }
        }

        private static int FilterGround(List<Item> list, int before, Func<Vector3, bool> onGround)
        {
            int kept = before;
            for (int i = before; i < list.Count; i++)
                if (onGround(list[i].Position)) list[kept++] = list[i];
            list.RemoveRange(kept, list.Count - kept);
            return kept - before;
        }

        internal static void Scatter(Vector3[] vertices, Vector2[] uvs, Color[] colours, Vector3[] normals, int[] triangles,
            Matrix4x4 localToWorld, float density, FloraEdgeMap? edges, List<Item> ferns, List<Item> clovers)
            => Scatter(vertices, uvs, colours, normals, triangles, localToWorld, density, edges, ferns, clovers, null, true);

        internal static void Scatter(Vector3[] vertices, Vector2[] uvs, Color[] colours, Vector3[] normals, int[] triangles,
            Matrix4x4 localToWorld, float density, FloraEdgeMap? edges, List<Item> ferns, List<Item> clovers,
            List<Item>? tallTufts, bool allowFerns)
        {
            bool hasUv = uvs != null && uvs.Length == vertices.Length;
            bool hasCol = colours != null && colours.Length == vertices.Length;
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var normalMatrix = localToWorld.inverse.transpose;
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
                    var vn = normalMatrix.MultiplyVector(normals[i0] + normals[i1] + normals[i2]);
                    if (Vector3.Dot(vn, n) < 0) n = -n;
                }
                else if (localToWorld.determinant < 0) n = -n;
                if (n.y <= FoliageGrass.UpFacing) continue;
                float area = len * .5f * invUnit2;
                var centre = (a + b + c) * (1f / 3f);
                uint state = FloraRng.SeedAt(centre, t + 137);
                float edge = edges != null ? edges.EdgeBoost(centre) : 0f;
                float expected = area * density * (1f + edge * .85f);
                int count = (int)expected;
                if (FloraRng.Next(ref state) < expected - count) count++;
                for (int k = 0; k < count; k++)
                {
                    float r1 = Mathf.Sqrt(FloraRng.Next(ref state)), r2 = FloraRng.Next(ref state);
                    float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                    var pos = a * wa + b * wb + c * wc;
                    float seed = FloraRng.Next(ref state);
                    float patch = FloraRng.PatchNoise(pos.x, pos.z, .022f, 41);
                    float pe = edges != null ? edges.EdgeBoost(pos) : edge;
                    // Forest biome: ferns cluster along path edges, rocks and damp patches; clover spreads as low cover.
                    // Field biome (lane B179): tall swaying meadow-grass tussocks replace ferns; zero woodland ferns.
                    bool isPrimary = allowFerns
                        ? (pe > .35f ? (FloraRng.Next(ref state) < .46f) : (patch > .58f && FloraRng.Next(ref state) < .32f))
                        : (pe > .30f ? (FloraRng.Next(ref state) < .54f) : (patch > .50f && FloraRng.Next(ref state) < .40f));
                    bool isFern = allowFerns && isPrimary;
                    bool isTuft = !allowFerns && isPrimary && tallTufts != null;
                    float scale = isFern
                        ? Mathf.Lerp(.68f, 1.25f, FloraRng.Next(ref state)) * (1f + pe * .28f)
                        : isTuft
                            ? Mathf.Lerp(.78f, 1.38f, FloraRng.Next(ref state)) * (1f + pe * .32f)
                            : Mathf.Lerp(.70f, 1.35f, FloraRng.Next(ref state));
                    var item = new Item
                    {
                        Position = pos,
                        Seed = seed,
                        Uv = hasUv ? uvs[i0] * wa + uvs[i1] * wb + uvs[i2] * wc : Vector2.zero,
                        Scale = scale,
                        Kind = isFern ? 0f : (isTuft ? 2f : 1f),
                        Colour = hasCol ? (Vector4)(colours[i0] * wa + colours[i1] * wb + colours[i2] * wc) : Vector4.one,
                    };
                    if (isFern) ferns.Add(item);
                    else if (isTuft) tallTufts!.Add(item);
                    else clovers.Add(item);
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
                if (g.FernCount > 0)
                {
                    SetupBlock(g.FernBlock, g.Source);
                    pass.Add(_fernMesh, _material, _cells, g.FernStart, g.FernCount, far, g.FernBlock);
                }
                if (g.CloverCount > 0)
                {
                    SetupBlock(g.CloverBlock, g.Source);
                    pass.Add(_cloverMesh, _material, _cells, g.CloverStart, g.CloverCount, far, g.CloverBlock);
                }
                if (g.TuftCount > 0)
                {
                    SetupBlock(g.TuftBlock, g.Source);
                    pass.Add(_tuftMesh, _material, _cells, g.TuftStart, g.TuftCount, far, g.TuftBlock);
                }
            }
        }

        private void SetupBlock(MaterialPropertyBlock block, Material source)
        {
            block.SetBuffer(ItemsId, _buffer);
            block.SetFloat(MaxDistId, Mathf.Max(MaxDistance, 1f));
            var tex = source.HasProperty(TexId) ? source.GetTexture(TexId) : null;
            block.SetTexture(TexId, tex != null ? tex : Texture2D.whiteTexture);
            block.SetVector(MaterialColourId, source.HasProperty(MaterialColourId) ? source.GetVector(MaterialColourId) : Vector4.one);
            float fog = source.HasProperty(FogEffectId) ? source.GetFloat(FogEffectId) : 1f;
            block.SetFloat(FogEffectId, source.IsKeywordEnabled("FFX_FOG") ? fog : 0f);
            block.SetVector(UvOffsetId, source.IsKeywordEnabled("FFX_UV_SCROLL") && source.HasProperty(UvOffsetId) ? source.GetVector(UvOffsetId) : Vector4.zero);
            block.SetVector(EmissivenessId, source.HasProperty(EmissivenessId) ? source.GetVector(EmissivenessId) : Vector4.zero);
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            _groups.Clear();
            Ferns = Clovers = TallTufts = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_fernMesh != null) CoreUtils.Destroy(_fernMesh);
            if (_cloverMesh != null) CoreUtils.Destroy(_cloverMesh);
            if (_tuftMesh != null) CoreUtils.Destroy(_tuftMesh);
        }

        /// <summary>
        /// Original procedural small woodland fern rosette: 6 arching curved fronds mapped to Quadrant 1 of
        /// <see cref="FloraTextures.Atlas"/> (pinnate fern frond, UV 0.5..1.0, 0..0.5).
        /// </summary>
        internal static Mesh SmallFernMesh()
        {
            const int fronds = 6;
            float[] tPos = { 0f, .30f, .62f, .86f, 1f };
            float[] archY = { 0f, .44f, .74f, .82f, .68f };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int f = 0; f < fronds; f++)
            {
                float ang = f * (Mathf.PI * 2f / fronds) + (f % 2) * .24f;
                float length = (f % 2 == 0) ? 2.5f : 1.95f;
                float lift = (f % 2 == 0) ? 2.0f : 1.55f;
                float hw = length * .44f;
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x);
                int bv = verts.Count;
                for (int s = 0; s < tPos.Length; s++)
                {
                    float t = tPos[s];
                    Vector3 mid = fwd * (t * length) + Vector3.up * (archY[s] * lift);
                    verts.Add(mid - right * hw + Vector3.up * .05f);
                    verts.Add(mid + right * hw + Vector3.up * .05f);
                    norms.Add((Vector3.up - right * .25f).normalized);
                    norms.Add((Vector3.up + right * .25f).normalized);
                    uvs.Add(new Vector2(.51f, Mathf.Lerp(.01f, .49f, t)));
                    uvs.Add(new Vector2(.99f, Mathf.Lerp(.01f, .49f, t)));
                    cols.Add(new Color(t, Mathf.Lerp(.68f, 1.02f, t), 0f, 1f));
                    cols.Add(new Color(t, Mathf.Lerp(.68f, 1.02f, t), 0f, 1f));
                }
                for (int s = 0; s < tPos.Length - 1; s++)
                {
                    int a = bv + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
            }
            var mesh = new Mesh { name = "FloraSmallFern", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>
        /// Original procedural clover / low broad-leaf rosette: 3 slightly tilted layered quads mapped to Quadrant 2
        /// of <see cref="FloraTextures.Atlas"/> (3-lobed clover cluster, UV 0..0.5, 0.5..1.0).
        /// </summary>
        internal static Mesh CloverMesh()
        {
            const int layers = 3;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int l = 0; l < layers; l++)
            {
                float ang = l * 2.0944f;
                float r = l == 0 ? 1.25f : .95f;
                float h = .32f + l * .22f;
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x);
                Vector3 center = fwd * (l * .25f) + Vector3.up * h;
                int b = verts.Count;
                verts.Add(center - fwd * r - right * r);
                verts.Add(center - fwd * r + right * r);
                verts.Add(center + fwd * r - right * r + Vector3.up * .18f);
                verts.Add(center + fwd * r + right * r + Vector3.up * .18f);
                Vector3 n = (Vector3.up - fwd * .15f).normalized;
                for (int k = 0; k < 4; k++) norms.Add(n);
                uvs.Add(new Vector2(.01f, .51f)); uvs.Add(new Vector2(.49f, .51f));
                uvs.Add(new Vector2(.01f, .99f)); uvs.Add(new Vector2(.49f, .99f));
                float ao = Mathf.Lerp(.74f, 1.0f, l / 2f);
                for (int k = 0; k < 4; k++) cols.Add(new Color(.5f + l * .2f, ao, 1f, 1f));
                idx.Add(b); idx.Add(b + 2); idx.Add(b + 1);
                idx.Add(b + 1); idx.Add(b + 2); idx.Add(b + 3);
            }
            var mesh = new Mesh { name = "FloraClover", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>
        /// Lane B179: tall arching meadow-grass tussock for open-field biomes (Mi'ihen, Calm Lands, Besaid slopes):
        /// 9 slender curved tapered grass blades rising gracefully above the short lawn grass, swaying in the breeze.
        /// Drawn solid without the fern atlas cut (<c>Kind = 2</c>).
        /// </summary>
        internal static Mesh FieldTuftMesh()
        {
            const int blades = 9;
            float[] tPos = { 0f, .36f, .70f };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int k = 0; k < blades; k++)
            {
                bool outer = k < 5;
                float ang = (outer ? k * (Mathf.PI * 2f / 5f) : (k - 5) * (Mathf.PI * 2f / 4f) + .42f) + (k % 3) * .11f;
                float h = outer ? Mathf.Lerp(3.6f, 5.4f, (k * 3 % 5) / 4f) : Mathf.Lerp(2.5f, 3.6f, ((k - 5) * 3 % 4) / 3f);
                float lean = outer ? h * Mathf.Lerp(.34f, .52f, (k % 3) / 2f) : h * .24f;
                float hw = outer ? .19f : .15f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-dir.z, 0f, dir.x);
                Vector3 root = dir * (outer ? .32f : .14f);
                Vector3 n = (Vector3.up * .48f + dir * .88f).normalized;
                int b = verts.Count;
                for (int s = 0; s < tPos.Length; s++)
                {
                    float t = tPos[s];
                    float w = hw * (1f - .68f * t);
                    Vector3 p = root + dir * (lean * t * t) + Vector3.up * (h * t * (1f - .08f * t));
                    float ao = Mathf.Lerp(.60f, 1.04f, t);
                    verts.Add(p - right * w);
                    verts.Add(p + right * w);
                    norms.Add(n);
                    norms.Add(n);
                    uvs.Add(Vector2.zero);
                    uvs.Add(Vector2.zero);
                    cols.Add(new Color(t, ao, 1f, 1f));
                    cols.Add(new Color(t, ao, 1f, 1f));
                }
                Vector3 tip = root + dir * lean + Vector3.up * (h * .92f);
                verts.Add(tip);
                norms.Add(n);
                uvs.Add(Vector2.zero);
                cols.Add(new Color(1f, 1.14f, 1f, 1f));

                for (int s = 0; s < tPos.Length - 1; s++)
                {
                    int a = b + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
                int top = b + (tPos.Length - 1) * 2;
                idx.Add(top); idx.Add(b + tPos.Length * 2); idx.Add(top + 1);
            }
            var mesh = new Mesh { name = "FloraFieldTuft", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
