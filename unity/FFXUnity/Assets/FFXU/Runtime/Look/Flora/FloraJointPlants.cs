#nullable enable
// FFXU (lane R12, kilika-woods): small grass tufts, moss cushions and tiny ferns sprouting strictly from the sunk
// mortar joints and overgrown edges of paved pathways, placed from the same PathReliefMap height/joint map that
// drives the path normal map. Split into thread-safe ComputeData (runs on B83's worker thread) + ApplyData (1 GPU upload).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraJointPlants : IDisposable
    {
        internal struct ExtractedPathSource
        {
            public int MaterialIndex;
            public Vector3[] Verts;
            public Vector3[] Norms;
            public Vector2[] Uvs;
            public Color[] Cols;
            public int[] Tris;
            public Matrix4x4 ToWorld;
            public PathKind Kind;
            public PathReliefMap Relief;
        }

        internal struct GroupRange
        {
            public int MaterialIndex;
            public int TuftStart, TuftCount;
            public int MossStart, MossCount;
            public int FernStart, FernCount;
        }

        internal sealed class ComputedJointData
        {
            public List<JointItem> AllItems = new List<JointItem>();
            public List<GroupRange> Groups = new List<GroupRange>();
            public List<Vector3> Samples = new List<Vector3>();
            public int TuftCount, MossCount, FernCount;
            public double ComputeMs;
            public readonly PlantCells Cells = new PlantCells();
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct JointItem
        {
            public Vector3 Position;
            public float Seed;
            public Vector2 Uv;
            public float Scale;
            public float Kind; // 0 = grass tuft, 1 = moss cushion, 2 = tiny crevice fern
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        /// <summary>The meshes' vertices, by kind (<see cref="JointTuftMesh"/>, <see cref="MossCushionMesh"/>, <see cref="TinyFernMesh"/>).</summary>
        internal static readonly int[] Vertices = { 30, 12, 32 };

        /// <summary>How far a plant can be drawn from its place along any axis: its mesh's size and its sway, in step with
        /// <c>JointVert</c>.</summary>
        internal static float Reach(JointItem b) => b.Scale * (b.Kind < .5f ? 1.2f + .32f * PlantCells.Sway
            : b.Kind < 1.5f ? .7f + .05f * PlantCells.Sway : 1.3f + .42f * PlantCells.Sway);
        internal const float MaxStoneTopHeight = .44f;
        internal const float MinJointMask = .42f;
        internal const float MinCenterJointMask = .60f;
        internal const float MaxCenterHeight = .36f;

        private static readonly int ItemsId = Shader.PropertyToID("_FloraJointItems");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int AtlasId = Shader.PropertyToID("_FloraAtlas");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int FogEffectId = Shader.PropertyToID("_FogEffect");
        private static readonly int EmissivenessId = Shader.PropertyToID("_Emissiveness");
        private static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");

        private sealed class Group
        {
            public Material Source = null!;
            public int TuftStart, TuftCount, MossStart, MossCount, FernStart, FernCount;
            public readonly MaterialPropertyBlock TuftBlock = new MaterialPropertyBlock();
            public readonly MaterialPropertyBlock MossBlock = new MaterialPropertyBlock();
            public readonly MaterialPropertyBlock FernBlock = new MaterialPropertyBlock();
        }

        private readonly Material? _material;
        private readonly Mesh _tuftMesh, _mossMesh, _fernMesh;
        private readonly List<Group> _groups = new List<Group>();
        private readonly List<Vector3> _samples = new List<Vector3>();
        private bool _atlasBound;
        private GraphicsBuffer? _buffer;
        private PlantCells? _cells;

        public int TuftCount { get; private set; }
        public int MossCount { get; private set; }
        public int FernCount { get; private set; }
        public int Total => TuftCount + MossCount + FernCount;
        public IReadOnlyList<Vector3> Samples => _samples;
        public float MaxDistance { get; set; } = 240f;
        public int MaxItems { get; set; } = 9000;
        public double BuildMs { get; private set; }

        public FloraJointPlants()
        {
            var shader = Resources.Load<Shader>("FloraJointPlant");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
            {
                _material = new Material(shader) { name = "FloraJointPlant", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (QualitySettings.antiAliasing > 1) _material.SetFloat(AlphaToMaskId, 1f);
            }
            _tuftMesh = JointTuftMesh();
            _mossMesh = MossCushionMesh();
            _fernMesh = TinyFernMesh();
        }

        private void EnsureAtlas()
        {
            if (_atlasBound || _material == null) return;
            _material.SetTexture(AtlasId, FloraTextures.Atlas);
            _atlasBound = true;
        }

        internal static float PathEdgeFactor(Vector3 pos, RoomMap.WalkGeometry? floor)
        {
            if (floor == null) return .5f;
            var f = floor.SampleField(pos.x, pos.z);
            float away = f.x;
            if (away >= 2f) return Mathf.Clamp01(.55f + (away - 2f) / 14f);
            float maxNear = Mathf.Max(
                Mathf.Max(floor.SampleField(pos.x + 15f, pos.z).x, floor.SampleField(pos.x - 15f, pos.z).x),
                Mathf.Max(floor.SampleField(pos.x, pos.z + 15f).x, floor.SampleField(pos.x, pos.z - 15f).x));
            return Mathf.Clamp01(maxNear / 12f) * .65f;
        }

        internal static bool EvaluateJointSample(PathReliefMap relief, Vector2 uv, float edgeFactor, PathKind pathKind,
            ref uint rng, out int plantKind, out float scale, bool allowFerns = true)
        {
            plantKind = 0;
            scale = 0f;
            float h = relief.SampleHeight(uv);
            float joint = relief.SampleJoint(uv);

            if (h > MaxStoneTopHeight || joint < MinJointMask) return false;

            bool inWalkingCenter = edgeFactor < .30f;
            if (inWalkingCenter)
            {
                if (joint < MinCenterJointMask || h > MaxCenterHeight) return false;
                float centerKeep = pathKind == PathKind.PavedStone ? .12f : .06f;
                if (FloraRng.Next(ref rng) > centerKeep * Mathf.Clamp01((joint - .50f) * 2.5f)) return false;
                plantKind = FloraRng.Next(ref rng) < .45f ? 1 : 0;
                scale = Mathf.Lerp(.48f, .78f, FloraRng.Next(ref rng));
                return true;
            }

            float edgeKeep = Mathf.Lerp(.28f, .86f, edgeFactor) * Mathf.Clamp01((joint - .34f) * 1.8f);
            if (pathKind == PathKind.OvergrownPath) edgeKeep *= .55f;
            if (FloraRng.Next(ref rng) > edgeKeep) return false;

            float roll = FloraRng.Next(ref rng);
            if (allowFerns && pathKind == PathKind.PavedStone && edgeFactor >= .45f && joint >= .52f && roll < .18f)
            {
                plantKind = 2;
                scale = Mathf.Lerp(.62f, 1.05f, FloraRng.Next(ref rng)) * Mathf.Lerp(.82f, 1.15f, edgeFactor);
            }
            else if (roll < .72f)
            {
                plantKind = 0;
                scale = Mathf.Lerp(.62f, 1.12f, FloraRng.Next(ref rng)) * Mathf.Lerp(.78f, 1.20f, edgeFactor);
            }
            else
            {
                plantKind = 1;
                scale = Mathf.Lerp(.55f, .92f, FloraRng.Next(ref rng));
            }
            return true;
        }

        /// <summary>Pure worker-thread joint plant scatter (zero Unity object calls).</summary>
        internal static ComputedJointData? ComputeData(IReadOnlyList<ExtractedPathSource> sources,
            RoomMap.WalkGeometry? floor, float? waterLevel, bool highQuality, int maxItems = 9000,
            Func<Vector3, bool>? groundFilter = null, float densityScale = 1f, FloraBiome biome = FloraBiome.Forest)
        {
            var sw = Stopwatch.StartNew();
            if (sources == null || sources.Count == 0 || densityScale <= 0f) return null;
            bool allowFerns = FloraBiomeRules.AllowsFerns(biome);
            float scale = Mathf.Clamp01(densityScale);

            float totalArea = 0f;
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                totalArea += FoliageGrass.UpArea(s.Verts, s.Tris, s.Norms, s.ToWorld);
            }

            int cap = highQuality ? maxItems : Mathf.Min(maxItems, 3500);
            float baseDensity = highQuality ? 52f : 24f;
            if (totalArea > 0f && cap > 0)
                baseDensity = Mathf.Min(baseDensity, (cap * 2.5f) / totalArea);
            if (scale < 1f)
            {
                cap = Mathf.RoundToInt(cap * scale);
                baseDensity *= scale;
            }
            if (cap <= 0 || baseDensity <= 0f) return null;

            var byMat = new Dictionary<int, (List<JointItem> Tufts, List<JointItem> Moss, List<JointItem> Ferns)>();
            var matOrder = new List<int>();
            int runningCount = 0;

            for (int i = 0; i < sources.Count && runningCount < cap; i++)
            {
                var s = sources[i];
                if (!byMat.TryGetValue(s.MaterialIndex, out var lists))
                {
                    lists = (new List<JointItem>(), new List<JointItem>(), new List<JointItem>());
                    byMat[s.MaterialIndex] = lists;
                    matOrder.Add(s.MaterialIndex);
                }
                int before = lists.Tufts.Count + lists.Moss.Count + lists.Ferns.Count;
                Scatter(s.Verts, s.Uvs, s.Cols, s.Norms, s.Tris, s.ToWorld, s.Relief, s.Kind, baseDensity,
                    floor, waterLevel, groundFilter, cap - runningCount, lists.Tufts, lists.Moss, lists.Ferns, allowFerns);
                int after = lists.Tufts.Count + lists.Moss.Count + lists.Ferns.Count;
                runningCount += after - before;
            }

            if (runningCount == 0) return null;
            var result = new ComputedJointData();
            result.AllItems = new List<JointItem>(runningCount);
            for (int i = 0; i < matOrder.Count; i++)
            {
                int mi = matOrder[i];
                var (tufts, moss, ferns) = byMat[mi];
                if (tufts.Count == 0 && moss.Count == 0 && ferns.Count == 0) continue;
                var gr = new GroupRange { MaterialIndex = mi };
                gr.TuftStart = result.AllItems.Count; gr.TuftCount = tufts.Count; result.AllItems.AddRange(tufts);
                gr.MossStart = result.AllItems.Count; gr.MossCount = moss.Count; result.AllItems.AddRange(moss);
                gr.FernStart = result.AllItems.Count; gr.FernCount = ferns.Count; result.AllItems.AddRange(ferns);
                result.TuftCount += tufts.Count;
                result.MossCount += moss.Count;
                result.FernCount += ferns.Count;
                result.Groups.Add(gr);
            }
            int stride = Math.Max(1, result.AllItems.Count / 400);
            for (int i = 0; i < result.AllItems.Count; i += stride)
                result.Samples.Add(result.AllItems[i].Position);
            foreach (var gr in result.Groups)
            {
                result.Cells.Add(result.AllItems, gr.TuftStart, gr.TuftCount, Vertices[0], b => b.Position, Reach);
                result.Cells.Add(result.AllItems, gr.MossStart, gr.MossCount, Vertices[1], b => b.Position, Reach);
                result.Cells.Add(result.AllItems, gr.FernStart, gr.FernCount, Vertices[2], b => b.Position, Reach);
            }
            result.ComputeMs = sw.Elapsed.TotalMilliseconds;
            return result;
        }

        /// <summary>Main-thread GPU buffer upload of precomputed joint plants (~0.1 ms).</summary>
        public void ApplyData(ComputedJointData? data, IReadOnlyList<Material> materials)
        {
            Clear();
            if (data == null || data.AllItems.Count == 0) return;
            var sw = Stopwatch.StartNew();
            EnsureAtlas();
            for (int i = 0; i < data.Groups.Count; i++)
            {
                var gr = data.Groups[i];
                if (gr.MaterialIndex < 0 || gr.MaterialIndex >= materials.Count || materials[gr.MaterialIndex] == null) continue;
                _groups.Add(new Group
                {
                    Source = materials[gr.MaterialIndex],
                    TuftStart = gr.TuftStart, TuftCount = gr.TuftCount,
                    MossStart = gr.MossStart, MossCount = gr.MossCount,
                    FernStart = gr.FernStart, FernCount = gr.FernCount,
                });
            }
            _samples.AddRange(data.Samples);
            TuftCount = data.TuftCount;
            MossCount = data.MossCount;
            FernCount = data.FernCount;
            _cells = data.Cells;
            if (_material != null && _groups.Count > 0)
            {
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.AllItems.Count, Stride) { name = "FloraJointPlants" };
                _buffer.SetData(data.AllItems);
            }
            BuildMs = sw.Elapsed.TotalMilliseconds;
        }

        internal static void Scatter(Vector3[] vertices, Vector2[] uvs, Color[]? colours, Vector3[]? normals, int[] triangles,
            Matrix4x4 localToWorld, PathReliefMap relief, PathKind pathKind, float density, RoomMap.WalkGeometry? floor,
            float? waterLevel, Func<Vector3, bool>? groundFilter, int budget,
            List<JointItem> tufts, List<JointItem> moss, List<JointItem> ferns, bool allowFerns = true)
        {
            if (density <= 0f || budget <= 0 || uvs == null || uvs.Length != vertices.Length) return;
            bool hasCol = colours != null && colours.Length == vertices.Length;
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var nm = localToWorld.inverse.transpose;
            bool flipDet = localToWorld.determinant < 0f;
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            int added = 0;

            for (int t = 0; t + 2 < triangles.Length && added < budget; t += 3)
            {
                int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
                var a = localToWorld.MultiplyPoint3x4(vertices[i0]);
                var b = localToWorld.MultiplyPoint3x4(vertices[i1]);
                var c = localToWorld.MultiplyPoint3x4(vertices[i2]);
                var cross = Vector3.Cross(b - a, c - a);
                float len = cross.magnitude;
                if (len < 1e-6f) continue;
                var n = cross / len;
                if (hasNorm)
                {
                    var vn = nm.MultiplyVector(normals![i0] + normals[i1] + normals[i2]);
                    if (Vector3.Dot(vn, n) < 0f) n = -n;
                }
                else if (flipDet) n = -n;
                if (n.y <= .65f) continue;

                var centre = (a + b + c) * (1f / 3f);
                if (waterLevel is { } wl && centre.y < wl + 1.5f) continue;
                float area = len * .5f * invUnit2;
                uint rng = FloraRng.SeedAt(centre, t + 1091);
                float expected = area * density;
                int count = (int)expected;
                if (FloraRng.Next(ref rng) < expected - count) count++;
                for (int k = 0; k < count && added < budget; k++)
                {
                    float r1 = Mathf.Sqrt(FloraRng.Next(ref rng)), r2 = FloraRng.Next(ref rng);
                    float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                    var pos = a * wa + b * wb + c * wc;
                    if (waterLevel is { } wlp && pos.y < wlp + 1.5f) continue;
                    if (groundFilter != null && !groundFilter(pos)) continue;

                    var uv = uvs[i0] * wa + uvs[i1] * wb + uvs[i2] * wc;
                    float edge = PathEdgeFactor(pos, floor);
                    if (!EvaluateJointSample(relief, uv, edge, pathKind, ref rng, out int plantKind, out float sc, allowFerns))
                        continue;

                    var col = hasCol ? (Vector4)(colours![i0] * wa + colours[i1] * wb + colours[i2] * wc) : Vector4.one;
                    var item = new JointItem
                    {
                        Position = pos,
                        Seed = FloraRng.Next(ref rng),
                        Uv = uv,
                        Scale = sc,
                        Kind = plantKind,
                        Colour = col,
                    };
                    if (plantKind == 0) tufts.Add(item);
                    else if (plantKind == 1) moss.Add(item);
                    else ferns.Add(item);
                    added++;
                }
            }
        }

        public void QueueDraws(FloraDrawPass pass)
        {
            if (_buffer == null || _material == null || Total == 0) return;
            float far = Mathf.Max(MaxDistance, 1f);
            for (int i = 0; i < _groups.Count; i++)
            {
                var g = _groups[i];
                if (g.Source == null) continue;
                if (g.TuftCount > 0)
                {
                    SetupBlock(g.TuftBlock, g.Source);
                    pass.Add(_tuftMesh, _material, _cells, g.TuftStart, g.TuftCount, far, g.TuftBlock);
                }
                if (g.MossCount > 0)
                {
                    SetupBlock(g.MossBlock, g.Source);
                    pass.Add(_mossMesh, _material, _cells, g.MossStart, g.MossCount, far, g.MossBlock);
                }
                if (g.FernCount > 0)
                {
                    SetupBlock(g.FernBlock, g.Source);
                    pass.Add(_fernMesh, _material, _cells, g.FernStart, g.FernCount, far, g.FernBlock);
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
            block.SetVector(EmissivenessId, source.HasProperty(EmissivenessId) ? source.GetVector(EmissivenessId) : Vector4.zero);
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            _groups.Clear();
            _samples.Clear();
            TuftCount = MossCount = FernCount = 0;
            BuildMs = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_tuftMesh != null) CoreUtils.Destroy(_tuftMesh);
            if (_mossMesh != null) CoreUtils.Destroy(_mossMesh);
            if (_fernMesh != null) CoreUtils.Destroy(_fernMesh);
        }

        internal static Mesh JointTuftMesh()
        {
            const int blades = 6;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int k = 0; k < blades; k++)
            {
                float ang = k * (Mathf.PI * 2f / blades) + (k % 2) * .25f;
                float h = (k % 2 == 0) ? 1.18f : .80f;
                float lean = (k % 2 == 0) ? .55f : .38f;
                float hw = .085f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-dir.z, 0f, dir.x);
                Vector3 root = dir * .08f;
                Vector3 mid = root + dir * (lean * .45f) + Vector3.up * (h * .58f);
                Vector3 tip = root + dir * lean + Vector3.up * h;
                Vector3 n = (Vector3.up + dir * .35f).normalized;
                int b = verts.Count;
                verts.Add(root - right * hw); verts.Add(root + right * hw);
                verts.Add(mid - right * (hw * .62f)); verts.Add(mid + right * (hw * .62f));
                verts.Add(tip);
                for (int m = 0; m < 5; m++) norms.Add(n);
                for (int m = 0; m < 5; m++) uvs.Add(Vector2.zero);
                cols.Add(new Color(0f, .58f, 0f, 1f)); cols.Add(new Color(0f, .58f, 0f, 1f));
                cols.Add(new Color(.5f, .88f, 0f, 1f)); cols.Add(new Color(.5f, .88f, 0f, 1f));
                cols.Add(new Color(1f, 1.06f, 0f, 1f));
                idx.Add(b); idx.Add(b + 2); idx.Add(b + 1);
                idx.Add(b + 1); idx.Add(b + 2); idx.Add(b + 3);
                idx.Add(b + 2); idx.Add(b + 4); idx.Add(b + 3);
            }
            var mesh = new Mesh { name = "FloraJointTuft", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        internal static Mesh MossCushionMesh()
        {
            // Compact low crevice moss dome (3 small tilted mossy tufts nestled tightly in mortar joints, never flat clover paddles)
            const int petals = 3;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int l = 0; l < petals; l++)
            {
                float ang = l * 2.0944f + .35f;
                float r = l == 0 ? .42f : .34f;
                float h = .09f + l * .05f;
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x);
                Vector3 c = fwd * (l * .10f) + Vector3.up * h;
                int b = verts.Count;
                verts.Add(c - fwd * r - right * r * .72f - Vector3.up * .05f);
                verts.Add(c - fwd * r + right * r * .72f - Vector3.up * .05f);
                verts.Add(c + fwd * r - right * r * .72f + Vector3.up * .07f);
                verts.Add(c + fwd * r + right * r * .72f + Vector3.up * .07f);
                for (int m = 0; m < 4; m++) norms.Add((Vector3.up + fwd * .25f).normalized);
                uvs.Add(new Vector2(.01f, .51f)); uvs.Add(new Vector2(.49f, .51f));
                uvs.Add(new Vector2(.01f, .99f)); uvs.Add(new Vector2(.49f, .99f));
                float ao = Mathf.Lerp(.64f, .92f, l / 2f);
                for (int m = 0; m < 4; m++) cols.Add(new Color(.06f, ao, 1f, 1f));
                idx.Add(b); idx.Add(b + 2); idx.Add(b + 1);
                idx.Add(b + 1); idx.Add(b + 2); idx.Add(b + 3);
            }
            var mesh = new Mesh { name = "FloraMossCushion", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        internal static Mesh TinyFernMesh()
        {
            const int fronds = 4;
            float[] tPos = { 0f, .38f, .74f, 1f };
            float[] archY = { 0f, .52f, .80f, .64f };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int f = 0; f < fronds; f++)
            {
                float ang = f * (Mathf.PI * 2f / fronds) + (f % 2) * .32f;
                float length = (f % 2 == 0) ? 1.18f : .90f;
                float lift = (f % 2 == 0) ? .94f : .72f;
                float hw = length * .40f;
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x);
                int bv = verts.Count;
                for (int s = 0; s < tPos.Length; s++)
                {
                    float t = tPos[s];
                    Vector3 mid = fwd * (t * length) + Vector3.up * (archY[s] * lift + .04f);
                    verts.Add(mid - right * hw);
                    verts.Add(mid + right * hw);
                    norms.Add((Vector3.up - right * .2f).normalized);
                    norms.Add((Vector3.up + right * .2f).normalized);
                    uvs.Add(new Vector2(.51f, Mathf.Lerp(.01f, .49f, t)));
                    uvs.Add(new Vector2(.99f, Mathf.Lerp(.01f, .49f, t)));
                    cols.Add(new Color(t, Mathf.Lerp(.68f, 1.04f, t), 1f, 1f));
                    cols.Add(new Color(t, Mathf.Lerp(.68f, 1.04f, t), 1f, 1f));
                }
                for (int s = 0; s < tPos.Length - 1; s++)
                {
                    int a = bv + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
            }
            var mesh = new Mesh { name = "FloraTinyFern", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
