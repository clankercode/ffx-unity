#nullable enable
// FFXU (lane R9, flora): rule-generated underwater plant life on any room's seabed — swaying sea grass meadows,
// tall undulating kelp-like ribbons, small branching corals / sea fans, and drifting underwater plant matter.
// Original procedural meshes and shaders; never touches the water surface itself (lane R8 underwater).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraUnderwater : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct SeaItem
        {
            public Vector3 Position;
            public float Seed;
            public Vector3 Scale; // xz width, y height, headroom below water
            public float Kind;    // 0 = sea grass, 1 = kelp ribbon, 2 = coral fan, 3 = drifting plant mote
            public Vector4 Colour;
        }

        internal const int Stride = 48;
        /// <summary>The meshes' vertices, by kind (<see cref="SeaGrassMesh"/>, <see cref="KelpRibbonMesh"/>, <see cref="CoralFanMesh"/>, <see cref="MoteMesh"/>).</summary>
        internal static readonly int[] Vertices = { 36, 26, 18, 8 };

        /// <summary>How far a plant can be drawn from its place along any axis: its mesh's size (1.2 at scale 1, at most) and
        /// its sway and wave (a mote's drift), in step with <c>SeaVert</c>.</summary>
        internal static float Reach(SeaItem b)
        {
            float size = 1.2f * Mathf.Max(b.Scale.x, b.Scale.y);
            return b.Kind < .5f ? size + Mathf.Clamp(b.Scale.y * .26f, .6f, 2.4f) * PlantCells.Sway + b.Scale.y * .07f
                : b.Kind < 1.5f ? size + Mathf.Clamp(b.Scale.y * .22f, 1.2f, 4.2f) * PlantCells.Sway + b.Scale.y * .09f
                : b.Kind < 2.5f ? size + .2f * PlantCells.Sway : size + 10.5f;
        }
        private static readonly int ItemsId = Shader.PropertyToID("_FloraSea");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int AtlasId = Shader.PropertyToID("_FloraAtlas");

        private readonly Material? _material;
        private readonly Mesh _seaGrassMesh, _kelpMesh, _coralMesh, _moteMesh;
        private bool _atlasBound;
        private GraphicsBuffer? _buffer;
        private PlantCells? _cells;
        private readonly MaterialPropertyBlock _grassBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _kelpBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _coralBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _moteBlock = new MaterialPropertyBlock();
        private int _grassStart, _grassCount, _kelpStart, _kelpCount, _coralStart, _coralCount, _moteStart, _moteCount;

        public int SeaGrassCount => _grassCount;
        public int KelpCount => _kelpCount;
        public int CoralCount => _coralCount;
        public int MoteCount => _moteCount;
        public int Total => _grassCount + _kelpCount + _coralCount + _moteCount;
        public float MaxDistance { get; set; } = 460f;

        public FloraUnderwater()
        {
            var shader = Resources.Load<Shader>("FloraUnderwater");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null
                && SystemInfo.maxComputeBufferInputsVertex > 0)
            {
                _material = new Material(shader) { name = "FloraUnderwater", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            }
            _seaGrassMesh = SeaGrassMesh();
            _kelpMesh = KelpRibbonMesh();
            _coralMesh = CoralFanMesh();
            _moteMesh = MoteMesh();
        }

        private void EnsureAtlas()
        {
            if (_atlasBound || _material == null) return;
            _material.SetTexture(AtlasId, FloraTextures.Atlas);
            _atlasBound = true;
        }

        /// <summary>
        /// Lane B110: maximum vertical thickness (world units) of a flat water plane. Real flat water surfaces across
        /// all FFX rooms span &lt;= 1 u in Y, whereas distant curved horizon ocean bowls (klyt01 372 u, ptkl01 487 u,
        /// bsil00 881 u, bsil03 1243 u, lchb04 722 u) curve far above dry land while still passing a pure aspect check.
        /// </summary>
        internal const float MaxLevelWaterSpanY = 25f;

        /// <summary>True when a water renderer's world bounds describe a flat water surface, not a curved horizon bowl or waterfall.</summary>
        internal static bool IsLevelWaterBounds(Bounds b) =>
            b.size.y <= MaxLevelWaterSpanY && b.size.y < .05f * Mathf.Max(b.size.x, b.size.z);

        /// <summary>
        /// Lane B110: 2D XZ triangle index of a room's flat water meshes, answering whether an actual water surface
        /// triangle sits vertically above a candidate seabed point with at least <c>minDepth</c> headroom.
        /// </summary>
        internal sealed class WaterSurface
        {
            private const float CellSize = 40f;
            private const int MaxCellsPerTriangle = 25;

            private struct Tri
            {
                public Vector3 A, B, C;
                public float MinX, MaxX, MinZ, MaxZ, MaxY;
                public float InvDet;
            }

            private readonly List<Tri> _tris = new List<Tri>();
            private readonly Dictionary<long, List<int>> _cells = new Dictionary<long, List<int>>();
            private readonly List<int> _large = new List<int>();
            private float _minX = float.PositiveInfinity, _maxX = float.NegativeInfinity;
            private float _minZ = float.PositiveInfinity, _maxZ = float.NegativeInfinity;
            private float _maxY = float.NegativeInfinity;

            internal bool HasTriangles => _tris.Count > 0;
            internal float MinX => _minX;
            internal float MaxX => _maxX;
            internal float MinZ => _minZ;
            internal float MaxZ => _maxZ;
            internal float MaxY => _maxY;

            private static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

            internal void AddMesh(Vector3[] vertices, int[] triangles, Matrix4x4 localToWorld)
            {
                if (vertices == null || triangles == null) return;
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    var a = localToWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                    var b = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                    var c = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);
                    var cross = Vector3.Cross(b - a, c - a);
                    float len = cross.magnitude;
                    if (len < 1e-6f || Mathf.Abs(cross.y) < .5f * len) continue;
                    float det = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
                    if (Mathf.Abs(det) < 1e-6f) continue;

                    float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                    float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                    float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                    float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
                    float maxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));

                    int idx = _tris.Count;
                    _tris.Add(new Tri
                    {
                        A = a, B = b, C = c,
                        MinX = minX, MaxX = maxX, MinZ = minZ, MaxZ = maxZ, MaxY = maxY,
                        InvDet = 1f / det,
                    });
                    if (minX < _minX) _minX = minX;
                    if (maxX > _maxX) _maxX = maxX;
                    if (minZ < _minZ) _minZ = minZ;
                    if (maxZ > _maxZ) _maxZ = maxZ;
                    if (maxY > _maxY) _maxY = maxY;

                    int x0 = Mathf.FloorToInt(minX / CellSize), x1 = Mathf.FloorToInt(maxX / CellSize);
                    int z0 = Mathf.FloorToInt(minZ / CellSize), z1 = Mathf.FloorToInt(maxZ / CellSize);
                    long span = (long)(x1 - x0 + 1) * (z1 - z0 + 1);
                    if (span > MaxCellsPerTriangle)
                    {
                        _large.Add(idx);
                    }
                    else
                    {
                        for (int cx = x0; cx <= x1; cx++)
                            for (int cz = z0; cz <= z1; cz++)
                            {
                                long key = CellKey(cx, cz);
                                if (!_cells.TryGetValue(key, out var list))
                                {
                                    list = new List<int>(4);
                                    _cells.Add(key, list);
                                }
                                list.Add(idx);
                            }
                    }
                }
            }

            internal bool TryWaterAbove(float x, float y, float z, float minDepth, out float waterY)
            {
                waterY = 0f;
                if (_tris.Count == 0 || x < _minX || x > _maxX || z < _minZ || z > _maxZ || y > _maxY - minDepth)
                    return false;
                float minRequired = y + minDepth;
                float best = float.PositiveInfinity;
                bool found = false;

                int cx = Mathf.FloorToInt(x / CellSize), cz = Mathf.FloorToInt(z / CellSize);
                if (_cells.TryGetValue(CellKey(cx, cz), out var cell))
                    TestList(cell, x, z, minRequired, ref best, ref found);
                if (_large.Count > 0)
                    TestList(_large, x, z, minRequired, ref best, ref found);

                if (found) waterY = best;
                return found;
            }

            private void TestList(List<int> list, float x, float z, float minRequired, ref float best, ref bool found)
            {
                const float eps = -1e-4f;
                for (int i = 0; i < list.Count; i++)
                {
                    var tr = _tris[list[i]];
                    if (tr.MaxY < minRequired || x < tr.MinX || x > tr.MaxX || z < tr.MinZ || z > tr.MaxZ) continue;
                    float px = x - tr.A.x, pz = z - tr.A.z;
                    float bx = tr.B.x - tr.A.x, bz = tr.B.z - tr.A.z;
                    float cx = tr.C.x - tr.A.x, cz = tr.C.z - tr.A.z;
                    float u = (px * cz - cx * pz) * tr.InvDet;
                    if (u < eps) continue;
                    float v = (bx * pz - px * bz) * tr.InvDet;
                    if (v < eps || u + v > 1f - eps) continue;
                    float w = 1f - u - v;
                    float wy = w * tr.A.y + u * tr.B.y + v * tr.C.y;
                    if (wy >= minRequired && wy < best)
                    {
                        best = wy;
                        found = true;
                    }
                }
            }
        }

        /// <summary>
        /// Lane B369: minimum vertical clearance (world units; 1.5 u = 0.15 m) above a candidate seabed point and below
        /// its water surface within which an opaque map triangle counts as a solid floor/ceiling separating a dry
        /// lower space from an upper pool (e.g. mtgz07's dry tunnel at y=-117 beneath water0Shape3 at y=+51.1).
        /// </summary>
        internal const float OcclusionClearance = 1.5f;

        /// <summary>
        /// Lane B369: 2D XZ spatial index of opaque non-water map triangles inside a room's water footprint, answering
        /// whether solid room geometry (a cave ceiling, upper floor, or upper pool's seabed) lies vertically between a
        /// candidate surface point and the water surface above it.
        /// </summary>
        internal sealed class SolidOccluder
        {
            private const float CellSize = 16f;
            private const int MaxCellsPerTriangle = 64;

            private struct Tri
            {
                public float Ax, Ay, Az, By, Cy, Bx, Bz, Cx, Cz;
                public float MinX, MaxX, MinZ, MaxZ, MinY, MaxY;
                public float InvDet;
            }

            private sealed class CellBucket
            {
                public float MinY = float.PositiveInfinity;
                public float MaxY = float.NegativeInfinity;
                public readonly List<int> Tris = new List<int>(8);
            }

            private readonly List<Tri> _tris = new List<Tri>();
            private readonly Dictionary<long, CellBucket> _cells = new Dictionary<long, CellBucket>();
            private readonly List<int> _large = new List<int>();
            private float _minX = float.PositiveInfinity, _maxX = float.NegativeInfinity;
            private float _minZ = float.PositiveInfinity, _maxZ = float.NegativeInfinity;
            private float _minY = float.PositiveInfinity, _maxY = float.NegativeInfinity;
            private float _largeMinY = float.PositiveInfinity, _largeMaxY = float.NegativeInfinity;

            internal bool HasTriangles => _tris.Count > 0;

            private static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

            internal void AddMesh(Vector3[] vertices, int[] triangles, Matrix4x4 localToWorld,
                float clipMinX, float clipMaxX, float clipMinZ, float clipMaxZ, float clipMaxY)
            {
                if (vertices == null || triangles == null) return;
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    var a = localToWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                    var b = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                    var c = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);
                    float minY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                    if (minY >= clipMaxY) continue;
                    float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                    float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                    if (maxX < clipMinX || minX > clipMaxX) continue;
                    float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                    float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
                    if (maxZ < clipMinZ || minZ > clipMaxZ) continue;
                    var cross = Vector3.Cross(b - a, c - a);
                    float len = cross.magnitude;
                    if (len < 1e-6f || Mathf.Abs(cross.y) < .05f * len) continue;
                    float bx = b.x - a.x, bz = b.z - a.z;
                    float cx = c.x - a.x, cz = c.z - a.z;
                    float det = bx * cz - cx * bz;
                    if (Mathf.Abs(det) < 1e-6f) continue;

                    float maxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                    int idx = _tris.Count;
                    _tris.Add(new Tri
                    {
                        Ax = a.x, Ay = a.y, Az = a.z, By = b.y, Cy = c.y,
                        Bx = bx, Bz = bz, Cx = cx, Cz = cz,
                        MinX = minX, MaxX = maxX, MinZ = minZ, MaxZ = maxZ, MinY = minY, MaxY = maxY,
                        InvDet = 1f / det,
                    });
                    if (minX < _minX) _minX = minX;
                    if (maxX > _maxX) _maxX = maxX;
                    if (minZ < _minZ) _minZ = minZ;
                    if (maxZ > _maxZ) _maxZ = maxZ;
                    if (minY < _minY) _minY = minY;
                    if (maxY > _maxY) _maxY = maxY;

                    int x0 = Mathf.FloorToInt(minX / CellSize), x1 = Mathf.FloorToInt(maxX / CellSize);
                    int z0 = Mathf.FloorToInt(minZ / CellSize), z1 = Mathf.FloorToInt(maxZ / CellSize);
                    long span = (long)(x1 - x0 + 1) * (z1 - z0 + 1);
                    if (span > MaxCellsPerTriangle)
                    {
                        _large.Add(idx);
                        if (minY < _largeMinY) _largeMinY = minY;
                        if (maxY > _largeMaxY) _largeMaxY = maxY;
                    }
                    else
                    {
                        for (int gx = x0; gx <= x1; gx++)
                            for (int gz = z0; gz <= z1; gz++)
                            {
                                long key = CellKey(gx, gz);
                                if (!_cells.TryGetValue(key, out var bucket))
                                {
                                    bucket = new CellBucket();
                                    _cells.Add(key, bucket);
                                }
                                if (minY < bucket.MinY) bucket.MinY = minY;
                                if (maxY > bucket.MaxY) bucket.MaxY = maxY;
                                bucket.Tris.Add(idx);
                            }
                    }
                }
            }

            internal bool HasSolidBetween(float x, float yLo, float yHi, float z)
            {
                if (_tris.Count == 0 || yHi <= yLo || yLo >= _maxY || yHi <= _minY
                    || x < _minX || x > _maxX || z < _minZ || z > _maxZ)
                    return false;
                int cx = Mathf.FloorToInt(x / CellSize), cz = Mathf.FloorToInt(z / CellSize);
                if (_cells.TryGetValue(CellKey(cx, cz), out var cell)
                    && cell.MaxY > yLo && cell.MinY < yHi
                    && TestList(cell.Tris, x, yLo, yHi, z))
                    return true;
                if (_large.Count > 0 && _largeMaxY > yLo && _largeMinY < yHi
                    && TestList(_large, x, yLo, yHi, z))
                    return true;
                return false;
            }

            private bool TestList(List<int> list, float x, float yLo, float yHi, float z)
            {
                const float eps = -1e-4f;
                for (int i = 0; i < list.Count; i++)
                {
                    var tr = _tris[list[i]];
                    if (tr.MaxY <= yLo || tr.MinY >= yHi || x < tr.MinX || x > tr.MaxX || z < tr.MinZ || z > tr.MaxZ) continue;
                    float px = x - tr.Ax, pz = z - tr.Az;
                    float u = (px * tr.Cz - tr.Cx * pz) * tr.InvDet;
                    if (u < eps) continue;
                    float v = (tr.Bx * pz - px * tr.Bz) * tr.InvDet;
                    if (v < eps || u + v > 1f - eps) continue;
                    float w = 1f - u - v;
                    float hy = w * tr.Ay + u * tr.By + v * tr.Cy;
                    if (hy > yLo && hy < yHi)
                        return true;
                }
                return false;
            }
        }

        internal static bool TryOpenWaterAbove(WaterSurface waterSurface, SolidOccluder? occluder,
            float x, float y, float z, float minDepth, out float waterY)
        {
            if (!waterSurface.TryWaterAbove(x, y, z, minDepth, out waterY)) return false;
            if (occluder != null && occluder.HasSolidBetween(x, y + OcclusionClearance, waterY - OcclusionClearance, z))
                return false;
            return true;
        }

        /// <summary>
        /// Scans all opaque, non-water, up-facing triangles below <paramref name="waterLevel"/> inside
        /// <paramref name="waterArea"/> (and under an actual water surface triangle when <paramref name="waterSurface"/>
        /// is supplied or water meshes exist in <paramref name="parts"/>) and scatters sea grass, kelp ribbons,
        /// small corals and drifting plant motes.
        /// </summary>
        public void Build(IReadOnlyList<ClassicLibrary.Part> parts, float waterLevel, Rect waterArea, bool highQuality,
            WaterSurface? waterSurface = null)
        {
            Clear();
            if (parts == null || parts.Count == 0) return;
            if (waterSurface == null)
            {
                WaterSurface? built = null;
                foreach (var p in parts)
                {
                    var r = p.Renderer;
                    if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                    if (!IsLevelWaterBounds(r.bounds)) continue;
                    var shared = r.sharedMaterials;
                    Vector3[]? wv = null;
                    for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                    {
                        var m = shared[s];
                        if (m == null || m.shader == null || m.shader.name != "FFXU/Classic/Water") continue;
                        wv ??= p.Mesh.vertices;
                        built ??= new WaterSurface();
                        built.AddMesh(wv, p.Mesh.GetTriangles(s), r.localToWorldMatrix);
                    }
                }
                if (built != null && built.HasTriangles) waterSurface = built;
            }
            if (waterSurface == null && (waterArea.width <= 1f || waterArea.height <= 1f)) return;
            if (waterSurface != null && !waterSurface.HasTriangles) return;
            float maxWaterY = waterSurface != null ? waterSurface.MaxY : waterLevel;

            var grassList = new List<SeaItem>();
            var kelpList = new List<SeaItem>();
            var coralList = new List<SeaItem>();
            var moteList = new List<SeaItem>();

            int maxGrass = highQuality ? 24000 : 9000;
            int maxKelp = highQuality ? 3200 : 1200;
            int maxCoral = highQuality ? 1200 : 450;
            int maxMotes = highQuality ? 1500 : 0;

            // first pass: build solid occluder for water footprint so dry floors beneath an upper pool are rejected
            SolidOccluder? occluder = null;
            if (waterSurface != null)
            {
                var occ = new SolidOccluder();
                float clipMaxY = waterSurface.MaxY - OcclusionClearance;
                foreach (var p in parts)
                {
                    var r = p.Renderer;
                    if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                    var b = r.bounds;
                    if (b.min.y >= clipMaxY || b.max.x < waterSurface.MinX || b.min.x > waterSurface.MaxX
                        || b.max.z < waterSurface.MinZ || b.min.z > waterSurface.MaxZ) continue;
                    var shared = r.sharedMaterials;
                    Vector3[]? ov = null;
                    var toWorld = r.localToWorldMatrix;
                    for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                    {
                        var m = shared[s];
                        if (m == null || m.shader == null) continue;
                        string sn = m.shader.name;
                        if (sn != "FFXU/Classic/Map" && sn != "FFXU/Flora/MossMap" && sn != "FFXU/Flora/LakeMap") continue;
                        if (m.IsKeywordEnabled("FFX_ALPHA_TEST") || m.GetFloat("_DstBlend") > .5f || m.GetFloat("_ZWrite") < .5f) continue;
                        ov ??= p.Mesh.vertices;
                        occ.AddMesh(ov, p.Mesh.GetTriangles(s), toWorld,
                            waterSurface.MinX, waterSurface.MaxX, waterSurface.MinZ, waterSurface.MaxZ, clipMaxY);
                    }
                }
                if (occ.HasTriangles) occluder = occ;
            }

            // second pass: total seabed area so density stays bounded in huge ocean rooms
            var seabed = new List<(Vector3[] V, Vector3[] N, Color[] C, int[] Tris, Matrix4x4 M, Vector4 MatCol)>();
            float totalArea = 0f;
            HashSet<long>? above = null; // lane B65: the map's vertices above the water, built when a seabed is found
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            foreach (var p in parts)
            {
                var r = p.Renderer;
                if (r == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                var b = r.bounds;
                if (b.min.y > maxWaterY - 2.5f) continue;
                var shared = r.sharedMaterials;
                Vector3[]? verts = null, norms = null;
                Color[]? cols = null;
                var toWorld = r.localToWorldMatrix;
                for (int s = 0; s < p.Mesh.subMeshCount && s < shared.Length; s++)
                {
                    var m = shared[s];
                    if (m == null || m.shader == null) continue;
                    string sn = m.shader.name;
                    if (sn != "FFXU/Classic/Map" && sn != "FFXU/Flora/MossMap" && sn != "FFXU/Flora/LakeMap") continue;
                    if (m.IsKeywordEnabled("FFX_ALPHA_TEST") || m.GetFloat("_DstBlend") > .5f || m.GetFloat("_ZWrite") < .5f) continue;
                    verts ??= p.Mesh.vertices;
                    norms ??= p.Mesh.normals;
                    cols ??= p.Mesh.colors;
                    var tris = p.Mesh.GetTriangles(s);
                    var matCol = m.HasProperty("_MaterialColour") ? m.GetVector("_MaterialColour") : Vector4.one;
                    float area = SeabedArea(verts, tris, norms, toWorld, waterLevel, waterArea, waterSurface, occluder);
                    if (area <= 0f) continue;
                    above ??= VerticesAbove(parts, waterLevel);
                    float mirrored = MirroredShare(verts, norms, tris, toWorld, waterLevel, waterArea, above, waterSurface, occluder);
                    bool reflection = mirrored >= ReflectionShare;
                    if (SeabedLog) LogSeabedPart(p, r, s, verts, norms, tris, toWorld, waterLevel, area, mirrored, reflection);
                    if (reflection) continue;
                    totalArea += area;
                    seabed.Add((verts, norms, cols, tris, toWorld, matCol));
                }
            }
            if (totalArea <= 0f) return;

            float baseDensity = highQuality ? 38f : 16f;
            float grassDensity = Mathf.Min(baseDensity, maxGrass / totalArea);
            float kelpDensity = Mathf.Min(highQuality ? 4.0f : 1.6f, maxKelp / totalArea);
            float coralDensity = Mathf.Min(highQuality ? 1.4f : .6f, maxCoral / totalArea);
            float moteDensity = maxMotes > 0 ? Mathf.Min(1.6f, maxMotes / totalArea) : 0f;

            foreach (var src in seabed)
            {
                ScatterSeabed(src.V, src.C, src.N, src.Tris, src.M, src.MatCol, waterLevel, waterArea, waterSurface, occluder,
                    grassDensity, kelpDensity, coralDensity, moteDensity, grassList, kelpList, coralList, moteList,
                    maxGrass, maxKelp, maxCoral, maxMotes);
            }

            var all = new List<SeaItem>(grassList.Count + kelpList.Count + coralList.Count + moteList.Count);
            _grassStart = 0; _grassCount = grassList.Count; all.AddRange(grassList);
            _kelpStart = all.Count; _kelpCount = kelpList.Count; all.AddRange(kelpList);
            _coralStart = all.Count; _coralCount = coralList.Count; all.AddRange(coralList);
            _moteStart = all.Count; _moteCount = moteList.Count; all.AddRange(moteList);

            if (all.Count > 0 && _material != null)
            {
                EnsureAtlas();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, all.Count, Stride) { name = "FloraUnderwater" };
                _buffer.SetData(all);
            }
        }

        internal struct ExtractedSeabedPart
        {
            public Vector3[] Verts;
            public Vector3[] Norms;
            public Color[] Cols;
            public List<(int[] Tris, Vector4 MatCol)> OpaqueSubmeshes;
            public Matrix4x4 ToWorld;
            public float MinY;
            public float MaxY;
        }

        internal sealed class BuiltData
        {
            public readonly List<SeaItem> AllItems = new List<SeaItem>();
            public int GrassStart, GrassCount, KelpStart, KelpCount, CoralStart, CoralCount, MoteStart, MoteCount;
            public readonly PlantCells Cells = new PlantCells();
        }

        /// <summary>Lane B83: thread-safe worker computation of underwater flora over pre-extracted parts.</summary>
        internal static BuiltData ComputeData(
            IReadOnlyList<ExtractedSeabedPart> parts, float waterLevel, Rect waterArea, bool highQuality,
            WaterSurface? waterSurface = null)
        {
            var result = new BuiltData();
            if (parts == null || parts.Count == 0) return result;
            if (waterSurface != null)
            {
                if (!waterSurface.HasTriangles) return result;
            }
            else if (waterArea.width <= 1f || waterArea.height <= 1f)
            {
                return result;
            }
            float maxWaterY = waterSurface != null ? waterSurface.MaxY : waterLevel;

            var grassList = new List<SeaItem>();
            var kelpList = new List<SeaItem>();
            var coralList = new List<SeaItem>();
            var moteList = new List<SeaItem>();

            int maxGrass = highQuality ? 24000 : 9000;
            int maxKelp = highQuality ? 3200 : 1200;
            int maxCoral = highQuality ? 1200 : 450;
            int maxMotes = highQuality ? 1500 : 0;

            SolidOccluder? occluder = null;
            if (waterSurface != null)
            {
                var occ = new SolidOccluder();
                float clipMaxY = waterSurface.MaxY - OcclusionClearance;
                for (int pi = 0; pi < parts.Count; pi++)
                {
                    var p = parts[pi];
                    if (p.MinY >= clipMaxY || p.OpaqueSubmeshes.Count == 0) continue;
                    for (int si = 0; si < p.OpaqueSubmeshes.Count; si++)
                        occ.AddMesh(p.Verts, p.OpaqueSubmeshes[si].Tris, p.ToWorld,
                            waterSurface.MinX, waterSurface.MaxX, waterSurface.MinZ, waterSurface.MaxZ, clipMaxY);
                }
                if (occ.HasTriangles) occluder = occ;
            }

            var seabed = new List<(Vector3[] V, Vector3[] N, Color[] C, int[] Tris, Matrix4x4 M, Vector4 MatCol)>();
            float totalArea = 0f;
            HashSet<long>? above = null;

            for (int pi = 0; pi < parts.Count; pi++)
            {
                var p = parts[pi];
                if (p.MinY > maxWaterY - 2.5f || p.OpaqueSubmeshes.Count == 0) continue;
                for (int si = 0; si < p.OpaqueSubmeshes.Count; si++)
                {
                    var sub = p.OpaqueSubmeshes[si];
                    float area = SeabedArea(p.Verts, sub.Tris, p.Norms, p.ToWorld, waterLevel, waterArea, waterSurface, occluder);
                    if (area <= 0f) continue;
                    if (above == null)
                    {
                        above = new HashSet<long>();
                        for (int ai = 0; ai < parts.Count; ai++)
                        {
                            var ap = parts[ai];
                            if (ap.MaxY <= waterLevel) continue;
                            AddAbove(above, ap.Verts, ap.ToWorld, waterLevel);
                        }
                    }
                    float mirrored = MirroredShare(p.Verts, p.Norms, sub.Tris, p.ToWorld, waterLevel, waterArea, above, waterSurface, occluder);
                    if (mirrored >= ReflectionShare) continue;
                    totalArea += area;
                    seabed.Add((p.Verts, p.Norms, p.Cols, sub.Tris, p.ToWorld, sub.MatCol));
                }
            }
            if (totalArea <= 0f) return result;

            float baseDensity = highQuality ? 38f : 16f;
            float grassDensity = Mathf.Min(baseDensity, maxGrass / totalArea);
            float kelpDensity = Mathf.Min(highQuality ? 4.0f : 1.6f, maxKelp / totalArea);
            float coralDensity = Mathf.Min(highQuality ? 1.4f : .6f, maxCoral / totalArea);
            float moteDensity = maxMotes > 0 ? Mathf.Min(1.6f, maxMotes / totalArea) : 0f;

            foreach (var src in seabed)
            {
                ScatterSeabed(src.V, src.C, src.N, src.Tris, src.M, src.MatCol, waterLevel, waterArea, waterSurface, occluder,
                    grassDensity, kelpDensity, coralDensity, moteDensity, grassList, kelpList, coralList, moteList,
                    maxGrass, maxKelp, maxCoral, maxMotes);
            }

            result.GrassStart = 0; result.GrassCount = grassList.Count; result.AllItems.AddRange(grassList);
            result.KelpStart = result.AllItems.Count; result.KelpCount = kelpList.Count; result.AllItems.AddRange(kelpList);
            result.CoralStart = result.AllItems.Count; result.CoralCount = coralList.Count; result.AllItems.AddRange(coralList);
            result.MoteStart = result.AllItems.Count; result.MoteCount = moteList.Count; result.AllItems.AddRange(moteList);
            result.Cells.Add(result.AllItems, result.GrassStart, result.GrassCount, Vertices[0], b => b.Position, Reach);
            result.Cells.Add(result.AllItems, result.KelpStart, result.KelpCount, Vertices[1], b => b.Position, Reach);
            result.Cells.Add(result.AllItems, result.CoralStart, result.CoralCount, Vertices[2], b => b.Position, Reach);
            result.Cells.Add(result.AllItems, result.MoteStart, result.MoteCount, Vertices[3], b => b.Position, Reach);
            return result;
        }

        /// <summary>Lane B83: main-thread GPU buffer upload of precomputed underwater flora.</summary>
        internal void ApplyData(BuiltData? data)
        {
            Clear();
            if (data == null || data.AllItems.Count == 0) return;
            _grassStart = data.GrassStart; _grassCount = data.GrassCount;
            _kelpStart = data.KelpStart; _kelpCount = data.KelpCount;
            _coralStart = data.CoralStart; _coralCount = data.CoralCount;
            _moteStart = data.MoteStart; _moteCount = data.MoteCount;
            _cells = data.Cells;
            if (_material != null)
            {
                EnsureAtlas();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.AllItems.Count, Stride) { name = "FloraUnderwater" };
                _buffer.SetData(data.AllItems);
            }
        }

        /// <summary>Lane B65, dev builds: <c>--flora-seabed-log</c> names each map part that gives seabed area.</summary>
        private static readonly bool SeabedLog = BuildFlavor.IsDev && GameSettings.Flag("flora-seabed-log");

        /// <summary>
        /// Lane B65: the share of a submesh's seabed triangles (corners mirrored about the water plane) at which the
        /// submesh is the game's upside-down reflection of the land, not a seabed.
        /// </summary>
        internal const float ReflectionShare = .6f;
        /// <summary>How near (world units) a mirrored corner must come to a map vertex above the water.</summary>
        internal const float MirrorTolerance = 1.5f;

        private static long Cell(Vector3 p)
        {
            long x = (long)Mathf.Floor(p.x / MirrorTolerance) & 0x1FFFFF, y = (long)Mathf.Floor(p.y / MirrorTolerance) & 0x1FFFFF;
            long z = (long)Mathf.Floor(p.z / MirrorTolerance) & 0x1FFFFF;
            return (x << 42) | (y << 21) | z;
        }

        /// <summary>Every map vertex above <paramref name="waterLevel"/>, by cell of <see cref="MirrorTolerance"/>.</summary>
        internal static HashSet<long> VerticesAbove(IReadOnlyList<ClassicLibrary.Part> parts, float waterLevel)
        {
            var cells = new HashSet<long>();
            foreach (var p in parts)
            {
                if (p.Renderer == null || p.Mesh == null || !p.Mesh.isReadable) continue;
                if (p.Renderer.bounds.max.y <= waterLevel) continue;
                AddAbove(cells, p.Mesh.vertices, p.Renderer.localToWorldMatrix, waterLevel);
            }
            return cells;
        }

        internal static void AddAbove(HashSet<long> cells, Vector3[] vertices, Matrix4x4 localToWorld, float waterLevel)
        {
            for (int i = 0; i < vertices.Length; i++)
            {
                var w = localToWorld.MultiplyPoint3x4(vertices[i]);
                if (w.y > waterLevel) cells.Add(Cell(w));
            }
        }

        private static bool NearAbove(HashSet<long> cells, Vector3 p)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (cells.Contains(Cell(p + new Vector3(dx, dy, dz) * MirrorTolerance))) return true;
            return false;
        }

        /// <summary>
        /// Lane B159: counts a submesh's seabed triangles and how many of them have all three corners mirrored onto map
        /// vertices above the water plane. Lets callers aggregate across submeshes weighted by triangle count.
        /// </summary>
        internal static (int Seabed, int Mirrored) MirroredCounts(Vector3[] vertices, Vector3[]? normals, int[] triangles, Matrix4x4 localToWorld,
            float waterLevel, Rect waterArea, HashSet<long> above, WaterSurface? waterSurface = null, SolidOccluder? occluder = null)
        {
            if (above.Count == 0) return (0, 0);
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var nm = localToWorld.inverse.transpose;
            int seabed = 0, mirrored = 0;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!SeabedTriangle(vertices, triangles, t, hasNorm ? normals : null, localToWorld, nm, waterLevel, waterArea,
                        out var a, out var b, out var c, out _, waterSurface, out float localWaterY, occluder)) continue;
                seabed++;
                if (NearAbove(above, Mirror(a, localWaterY)) && NearAbove(above, Mirror(b, localWaterY))
                    && NearAbove(above, Mirror(c, localWaterY))) mirrored++;
            }
            return (seabed, mirrored);
        }

        /// <summary>
        /// Lane B65: the share of a submesh's seabed triangles whose three corners, mirrored about the water plane,
        /// each land on a map vertex above the water. FFX draws a river's reflection as a copy of the land turned upside
        /// down below the water (Kilika woods, klyt00: one part reaching from the river at 11.5 down to -200, where 249
        /// plants grew); its triangles mirror the banks vertex for vertex. A real seabed mirrors onto nothing.
        /// </summary>
        internal static float MirroredShare(Vector3[] vertices, Vector3[]? normals, int[] triangles, Matrix4x4 localToWorld,
            float waterLevel, Rect waterArea, HashSet<long> above, WaterSurface? waterSurface = null, SolidOccluder? occluder = null)
        {
            var (seabed, mirrored) = MirroredCounts(vertices, normals, triangles, localToWorld, waterLevel, waterArea, above, waterSurface, occluder);
            return seabed == 0 ? 0f : mirrored / (float)seabed;
        }

        private static Vector3 Mirror(Vector3 p, float waterLevel) => new Vector3(p.x, 2f * waterLevel - p.y, p.z);

        private static void LogSeabedPart(ClassicLibrary.Part p, Renderer r, int submesh, Vector3[] verts, Vector3[] norms,
            int[] tris, Matrix4x4 toWorld, float waterLevel, float area, float mirrored, bool reflection)
        {
            int up = 0, down = 0;
            var nm = toWorld.inverse.transpose;
            bool hasNorm = norms != null && norms.Length == verts.Length;
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                var a = toWorld.MultiplyPoint3x4(verts[tris[t]]);
                var b = toWorld.MultiplyPoint3x4(verts[tris[t + 1]]);
                var c = toWorld.MultiplyPoint3x4(verts[tris[t + 2]]);
                var geo = Vector3.Cross(b - a, c - a);
                if (geo.sqrMagnitude < 1e-12f) continue;
                if (hasNorm)
                {
                    var vn = nm.MultiplyVector(norms![tris[t]] + norms[tris[t + 1]] + norms[tris[t + 2]]);
                    if (vn.y > 0) up++; else down++;
                }
            }
            int windAgainst = 0;
            if (hasNorm)
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    var a = toWorld.MultiplyPoint3x4(verts[tris[t]]);
                    var b = toWorld.MultiplyPoint3x4(verts[tris[t + 1]]);
                    var c = toWorld.MultiplyPoint3x4(verts[tris[t + 2]]);
                    var vn = nm.MultiplyVector(norms![tris[t]] + norms[tris[t + 1]] + norms[tris[t + 2]]);
                    if (Vector3.Dot(vn, Vector3.Cross(b - a, c - a)) < 0) windAgainst++;
                }
            var bounds = r.bounds;
            string obj = p.Meta.ObjId?.ToString() ?? "-";
            Debug.Log(System.FormattableString.Invariant(
                $"ffx flora seabed: {r.gameObject.name}#{submesh} obj={obj} det={toWorld.determinant:F2} scale={r.transform.lossyScale} bounds y=[{bounds.min.y:F1},{bounds.max.y:F1}] water={waterLevel:F1} area={area:F1} m2 normals up/down={up}/{down} winding-against-normals={windAgainst}/{tris.Length / 3} mirrored-share={mirrored:F2} reflection={reflection}"));
        }

        private static float SeabedArea(Vector3[] vertices, int[] triangles, Vector3[] normals, Matrix4x4 localToWorld,
            float waterLevel, Rect waterArea, WaterSurface? waterSurface = null, SolidOccluder? occluder = null)
        {
            float area = 0f;
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var nm = localToWorld.inverse.transpose;
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!SeabedUpFacing(vertices, triangles, t, hasNorm ? normals : null, localToWorld, nm, waterLevel, waterArea,
                        waterSurface, out var a, out var b, out var c, out var mid, out float aWorld)) continue;
                if (waterSurface != null)
                {
                    int under = 0;
                    if (TryOpenWaterAbove(waterSurface, occluder, mid.x, mid.y, mid.z, 4.5f, out _)) under++;
                    if (TryOpenWaterAbove(waterSurface, occluder, a.x, a.y, a.z, 4.5f, out _)) under++;
                    if (TryOpenWaterAbove(waterSurface, occluder, b.x, b.y, b.z, 4.5f, out _)) under++;
                    if (TryOpenWaterAbove(waterSurface, occluder, c.x, c.y, c.z, 4.5f, out _)) under++;
                    if (under == 0) continue;
                    aWorld *= under * 0.25f;
                }
                area += aWorld * invUnit2;
            }
            return area;
        }

        private static bool SeabedUpFacing(Vector3[] vertices, int[] triangles, int t, Vector3[]? normals,
            Matrix4x4 localToWorld, Matrix4x4 normalMatrix, float waterLevel, Rect waterArea, WaterSurface? waterSurface,
            out Vector3 a, out Vector3 b, out Vector3 c, out Vector3 mid, out float worldArea)
        {
            int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];
            a = localToWorld.MultiplyPoint3x4(vertices[i0]);
            b = localToWorld.MultiplyPoint3x4(vertices[i1]);
            c = localToWorld.MultiplyPoint3x4(vertices[i2]);
            worldArea = 0f;
            mid = (a + b + c) * (1f / 3f);
            if (waterSurface != null)
            {
                float minY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                if (minY > waterSurface.MaxY - 4.5f) return false;
            }
            else
            {
                if (mid.y > waterLevel - 4.5f) return false;
                if (!waterArea.Contains(new Vector2(mid.x, mid.z))) return false;
            }
            var cross = Vector3.Cross(b - a, c - a);
            float len = cross.magnitude;
            if (len < 1e-6f) return false;
            var n = cross / len;
            if (normals != null)
            {
                var vn = normalMatrix.MultiplyVector(normals[i0] + normals[i1] + normals[i2]);
                if (Vector3.Dot(vn, n) < 0f) n = -n;
            }
            else if (localToWorld.determinant < 0f) n = -n;
            if (n.y < .48f) return false;
            worldArea = len * .5f;
            return true;
        }

        internal static bool SeabedTriangle(Vector3[] vertices, int[] triangles, int t, Vector3[]? normals,
            Matrix4x4 localToWorld, Matrix4x4 normalMatrix, float waterLevel, Rect waterArea,
            out Vector3 a, out Vector3 b, out Vector3 c, out float worldArea) =>
            SeabedTriangle(vertices, triangles, t, normals, localToWorld, normalMatrix, waterLevel, waterArea,
                out a, out b, out c, out worldArea, null, out _, null);

        internal static bool SeabedTriangle(Vector3[] vertices, int[] triangles, int t, Vector3[]? normals,
            Matrix4x4 localToWorld, Matrix4x4 normalMatrix, float waterLevel, Rect waterArea,
            out Vector3 a, out Vector3 b, out Vector3 c, out float worldArea,
            WaterSurface? waterSurface, out float localWaterY, SolidOccluder? occluder = null)
        {
            localWaterY = waterLevel;
            if (!SeabedUpFacing(vertices, triangles, t, normals, localToWorld, normalMatrix, waterLevel, waterArea,
                    waterSurface, out a, out b, out c, out var mid, out worldArea))
                return false;
            if (waterSurface != null
                && !TryOpenWaterAbove(waterSurface, occluder, mid.x, mid.y, mid.z, 4.5f, out localWaterY)
                && !TryOpenWaterAbove(waterSurface, occluder, a.x, a.y, a.z, 4.5f, out localWaterY)
                && !TryOpenWaterAbove(waterSurface, occluder, b.x, b.y, b.z, 4.5f, out localWaterY)
                && !TryOpenWaterAbove(waterSurface, occluder, c.x, c.y, c.z, 4.5f, out localWaterY))
                return false;
            return true;
        }

        private static void ScatterSeabed(Vector3[] vertices, Color[] colours, Vector3[] normals, int[] triangles,
            Matrix4x4 localToWorld, Vector4 matCol, float waterLevel, Rect waterArea, WaterSurface? waterSurface, SolidOccluder? occluder,
            float grassDensity, float kelpDensity, float coralDensity, float moteDensity,
            List<SeaItem> grassList, List<SeaItem> kelpList, List<SeaItem> coralList, List<SeaItem> moteList,
            int maxGrass, int maxKelp, int maxCoral, int maxMotes)
        {
            bool hasCol = colours != null && colours.Length == vertices.Length;
            bool hasNorm = normals != null && normals.Length == vertices.Length;
            var nm = localToWorld.inverse.transpose;
            const float invUnit2 = 1f / (FoliageGrass.UnitsPerMetre * FoliageGrass.UnitsPerMetre);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!SeabedTriangle(vertices, triangles, t, hasNorm ? normals : null, localToWorld, nm, waterLevel, waterArea,
                        out var a, out var b, out var c, out float worldArea, waterSurface, out _, occluder)) continue;
                float areaM2 = worldArea * invUnit2;
                var centre = (a + b + c) * (1f / 3f);
                uint state = FloraRng.SeedAt(centre, t + 911);
                int i0 = triangles[t], i1 = triangles[t + 1], i2 = triangles[t + 2];

                void Spawn(float density, int cap, List<SeaItem> dst, float kind)
                {
                    if (density <= 0f || dst.Count >= cap) return;
                    float expected = areaM2 * density;
                    int count = (int)expected;
                    if (FloraRng.Next(ref state) < expected - count) count++;
                    for (int k = 0; k < count && dst.Count < cap; k++)
                    {
                        float r1 = Mathf.Sqrt(FloraRng.Next(ref state)), r2 = FloraRng.Next(ref state);
                        float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                        var pos = a * wa + b * wb + c * wc;
                        float localWaterY = waterLevel;
                        if (waterSurface != null)
                        {
                            if (!waterSurface.TryWaterAbove(pos.x, pos.y, pos.z, 4.5f, out localWaterY)) continue;
                        }
                        float depthUnder = localWaterY - pos.y;
                        if (depthUnder < 4.5f) continue;
                        float seed = FloraRng.Next(ref state);
                        float bedNoise = FloraRng.PatchNoise(pos.x, pos.z, .016f, 23);
                        float detailNoise = FloraRng.PatchNoise(pos.x, pos.z, .055f, 71);
                        float patch = bedNoise * .7f + detailNoise * .3f;
                        // leave natural sandy lanes between sea-grass beds and kelp clusters
                        if (kind < .5f && patch < .34f) continue;
                        if (kind > .5f && kind < 1.5f && (patch < .46f || depthUnder < 14f)) continue;
                        if (kind > 1.5f && kind < 2.5f && detailNoise < .42f) continue;
                        if (waterSurface != null && occluder != null
                            && occluder.HasSolidBetween(pos.x, pos.y + OcclusionClearance, localWaterY - OcclusionClearance, pos.z))
                            continue;

                        Vector4 vc = hasCol ? (Vector4)(colours[i0] * wa + colours[i1] * wb + colours[i2] * wc) : Vector4.one;
                        vc = new Vector4(vc.x * matCol.x, vc.y * matCol.y, vc.z * matCol.z, 1f);
                        // keep a subtle floor so deep dark seabed plants stay readable as lush sea silhouettes
                        vc.x = Mathf.Max(vc.x, .24f); vc.y = Mathf.Max(vc.y, .32f); vc.z = Mathf.Max(vc.z, .28f);

                        float maxH = Mathf.Max(1.5f, depthUnder - 3.5f);
                        Vector3 scale;
                        if (kind < .5f) // sea grass clump
                        {
                            float h = Mathf.Min(maxH, Mathf.Lerp(2.8f, 8.2f, FloraRng.Next(ref state) * patch));
                            scale = new Vector3(Mathf.Lerp(.75f, 1.35f, FloraRng.Next(ref state)), h, depthUnder);
                        }
                        else if (kind < 1.5f) // tall kelp ribbon
                        {
                            float h = Mathf.Min(maxH, Mathf.Lerp(9.0f, 22.0f, FloraRng.Next(ref state)));
                            scale = new Vector3(Mathf.Lerp(.85f, 1.45f, FloraRng.Next(ref state)), h, depthUnder);
                        }
                        else if (kind < 2.5f) // branching coral / sea fan
                        {
                            float h = Mathf.Min(maxH, Mathf.Lerp(2.2f, 5.2f, FloraRng.Next(ref state)));
                            scale = new Vector3(h * Mathf.Lerp(.85f, 1.25f, FloraRng.Next(ref state)), h, depthUnder);
                        }
                        else // drifting organic mote suspended above the seabed
                        {
                            float lift = Mathf.Lerp(4f, Mathf.Min(depthUnder - 4f, 65f), FloraRng.Next(ref state));
                            pos.y += lift;
                            float sz = Mathf.Lerp(.25f, .62f, FloraRng.Next(ref state));
                            scale = new Vector3(sz, sz, depthUnder - lift);
                        }
                        dst.Add(new SeaItem { Position = pos, Seed = seed, Scale = scale, Kind = kind, Colour = vc });
                    }
                }

                Spawn(grassDensity, maxGrass, grassList, 0f);
                Spawn(kelpDensity, maxKelp, kelpList, 1f);
                Spawn(coralDensity, maxCoral, coralList, 2f);
                Spawn(moteDensity, maxMotes, moteList, 3f);
            }
        }

        public void QueueDraws(FloraDrawPass pass)
        {
            if (_buffer == null || _material == null || Total == 0) return;
            void Add(Mesh mesh, MaterialPropertyBlock block, int start, int count)
            {
                if (count <= 0) return;
                block.SetBuffer(ItemsId, _buffer);
                float far = Mathf.Max(MaxDistance, 1f);
                block.SetFloat(MaxDistId, far);
                pass.Add(mesh, _material!, _cells, start, count, far, block);
            }
            Add(_seaGrassMesh, _grassBlock, _grassStart, _grassCount);
            Add(_kelpMesh, _kelpBlock, _kelpStart, _kelpCount);
            Add(_coralMesh, _coralBlock, _coralStart, _coralCount);
            Add(_moteMesh, _moteBlock, _moteStart, _moteCount);
        }

        public void Clear()
        {
            _buffer?.Release();
            _buffer = null;
            _cells = null;
            _grassCount = _kelpCount = _coralCount = _moteCount = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
            if (_seaGrassMesh != null) CoreUtils.Destroy(_seaGrassMesh);
            if (_kelpMesh != null) CoreUtils.Destroy(_kelpMesh);
            if (_coralMesh != null) CoreUtils.Destroy(_coralMesh);
            if (_moteMesh != null) CoreUtils.Destroy(_moteMesh);
        }

        /// <summary>4 curving narrow sea-grass ribbons per clump (5 vertical segments for smooth S-wave current sway).</summary>
        internal static Mesh SeaGrassMesh()
        {
            const int blades = 4;
            float[] ys = { 0f, .25f, .52f, .78f, 1f };
            float[] ws = { .26f, .24f, .20f, .12f, 0f };
            // Asymmetric angles, heights and leans so clumps read organically rather than as rigid 90-degree crosses.
            float[] bladeAngles = { .15f, 1.82f, 3.28f, 4.95f };
            float[] bladeHeights = { 1f, .78f, .91f, .69f };
            float[] bladeLeans = { .68f, .52f, .61f, .45f };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int b = 0; b < blades; b++)
            {
                float ang = bladeAngles[b];
                Vector3 fwd = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x);
                Vector3 root = fwd * (.36f + (b % 2) * .09f) + right * ((b % 2 == 0 ? 1 : -1) * .18f);
                float hScale = bladeHeights[b];
                float lean = bladeLeans[b];
                int bv = verts.Count;
                for (int s = 0; s < ys.Length; s++)
                {
                    float y = ys[s];
                    Vector3 center = root + fwd * (y * y * lean) + Vector3.up * (y * hScale);
                    if (s == ys.Length - 1)
                    {
                        verts.Add(center);
                        norms.Add(fwd);
                        uvs.Add(new Vector2(.5f, 1f));
                        cols.Add(new Color(y, 1f, b / (float)blades, 1f));
                    }
                    else
                    {
                        verts.Add(center - right * ws[s]);
                        verts.Add(center + right * ws[s]);
                        norms.Add(fwd); norms.Add(fwd);
                        uvs.Add(new Vector2(0f, y));
                        uvs.Add(new Vector2(1f, y));
                        cols.Add(new Color(y, Mathf.Lerp(.55f, 1f, y), b / (float)blades, 1f));
                        cols.Add(new Color(y, Mathf.Lerp(.55f, 1f, y), b / (float)blades, 1f));
                    }
                }
                for (int s = 0; s < ys.Length - 2; s++)
                {
                    int a = bv + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
                int last = bv + (ys.Length - 2) * 2;
                idx.Add(last); idx.Add(last + 2); idx.Add(last + 1);
            }
            var mesh = new Mesh { name = "FloraSeaGrass", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>Tall ruffled kelp ribbon: 2 crossed undulating 6-segment ribbons with scalloped leafy edges.</summary>
        internal static Mesh KelpRibbonMesh()
        {
            const int segs = 6;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int r = 0; r < 2; r++)
            {
                float ang = r * 1.45f;
                Vector3 right = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 fwd = new Vector3(-right.z, 0f, right.x);
                int bv = verts.Count;
                for (int s = 0; s <= segs; s++)
                {
                    float y = s / (float)segs;
                    float ruffle = Mathf.Sin(y * Mathf.PI * 5f + r * 1.6f) * .16f;
                    float w = (.32f + .26f * Mathf.Sin(y * Mathf.PI)) * (1f - y * .55f);
                    Vector3 mid = fwd * (Mathf.Sin(y * Mathf.PI * 2.5f + r) * .28f) + Vector3.up * y;
                    if (s == segs)
                    {
                        verts.Add(mid);
                        norms.Add(fwd);
                        uvs.Add(new Vector2(.5f, 1f));
                        cols.Add(new Color(1f, 1.05f, r * .5f, 1f));
                    }
                    else
                    {
                        verts.Add(mid - right * (w + ruffle) + fwd * (ruffle * .6f));
                        verts.Add(mid + right * (w - ruffle) - fwd * (ruffle * .6f));
                        norms.Add(fwd); norms.Add(fwd);
                        uvs.Add(new Vector2(0f, y));
                        uvs.Add(new Vector2(1f, y));
                        cols.Add(new Color(y, Mathf.Lerp(.48f, 1.05f, y), r * .5f, 1f));
                        cols.Add(new Color(y, Mathf.Lerp(.48f, 1.05f, y), r * .5f, 1f));
                    }
                }
                for (int s = 0; s < segs - 1; s++)
                {
                    int a = bv + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
                int last = bv + (segs - 1) * 2;
                idx.Add(last); idx.Add(last + 2); idx.Add(last + 1);
            }
            var mesh = new Mesh { name = "FloraKelp", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>Branching 3D coral / lacy sea-fan cluster: 3 crossed curved cards mapped to Quadrant 3 of FloraTextures.Atlas.</summary>
        internal static Mesh CoralFanMesh()
        {
            const int fans = 3;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var idx = new List<int>();
            for (int f = 0; f < fans; f++)
            {
                float ang = f * (Mathf.PI / fans);
                Vector3 right = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 fwd = new Vector3(-right.z, 0f, right.x);
                int bv = verts.Count;
                float hw = .58f;
                verts.Add(-right * hw); verts.Add(right * hw);
                verts.Add(-right * (hw * 1.05f) + fwd * .10f + Vector3.up * .50f); verts.Add(right * (hw * 1.05f) + fwd * .10f + Vector3.up * .50f);
                verts.Add(-right * hw + fwd * .16f + Vector3.up * 1.0f); verts.Add(right * hw + fwd * .16f + Vector3.up * 1.0f);
                Vector3 n = (Vector3.up * .7f + fwd * .7f).normalized;
                for (int k = 0; k < 6; k++) norms.Add(n);
                uvs.Add(new Vector2(.51f, .51f)); uvs.Add(new Vector2(.99f, .51f));
                uvs.Add(new Vector2(.51f, .75f)); uvs.Add(new Vector2(.99f, .75f));
                uvs.Add(new Vector2(.51f, .99f)); uvs.Add(new Vector2(.99f, .99f));
                cols.Add(new Color(0f, .55f, 1f, 1f)); cols.Add(new Color(0f, .55f, 1f, 1f));
                cols.Add(new Color(.5f, .86f, 1f, 1f)); cols.Add(new Color(.5f, .86f, 1f, 1f));
                cols.Add(new Color(1f, 1.05f, 1f, 1f)); cols.Add(new Color(1f, 1.05f, 1f, 1f));
                idx.Add(bv); idx.Add(bv + 2); idx.Add(bv + 1); idx.Add(bv + 1); idx.Add(bv + 2); idx.Add(bv + 3);
                idx.Add(bv + 2); idx.Add(bv + 4); idx.Add(bv + 3); idx.Add(bv + 3); idx.Add(bv + 4); idx.Add(bv + 5);
            }
            var mesh = new Mesh { name = "FloraCoral", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>Tiny organic drifting plant-matter speck (crossed diamond) suspended in the underwater current.</summary>
        internal static Mesh MoteMesh()
        {
            var verts = new Vector3[]
            {
                new Vector3(0, .5f, 0), new Vector3(-.4f, 0, 0), new Vector3(.4f, 0, 0), new Vector3(0, -.5f, 0),
                new Vector3(0, .5f, 0), new Vector3(0, 0, -.4f), new Vector3(0, 0, .4f), new Vector3(0, -.5f, 0),
            };
            var norms = new Vector3[8];
            var cols = new Color[8];
            for (int i = 0; i < 8; i++) { norms[i] = Vector3.up; cols[i] = Color.white; }
            var idx = new int[] { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 };
            var mesh = new Mesh { name = "FloraSeaMote", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetColors(cols);
            mesh.SetIndices(idx, MeshTopology.Triangles, 0, calculateBounds: false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
