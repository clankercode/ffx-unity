#nullable enable
// FFXU (lane R12, kilika-woods): hanging (strands & catenary garlands) and climbing vines generated purely from
// the room's own geometry (branch undersides, tall tree canopies, steep tree trunks and rock faces).
// Split into thread-safe ComputeData (runs on B83's worker thread, 0 ms main thread) + ApplyData (single Mesh upload).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraVines : IDisposable
    {
        /// <summary>Walk-path headroom and placement constants (world units; 10 units = 1 metre).</summary>
        internal const float WalkPathClearRadius = 26f;
        internal const float WalkPathBlendRadius = 42f;
        internal const float WalkPathMinHeadroom = 36f;
        internal const float OffPathMinGroundClear = 12f;
        internal const float WaterMinClear = 8f;
        internal const float MinHangingLength = 12f;
        internal const float MaxSkyPartHeight = 450f;

        internal struct ExtractedSubmesh
        {
            public int[] Tris;
            public bool IsFoliage;
            public Vector4 MaterialColour;
        }

        internal struct ExtractedVinePart
        {
            public Vector3[] Verts;
            public Vector3[] Norms;
            public Color[] Cols;
            public List<ExtractedSubmesh> Submeshes;
            public Matrix4x4 ToWorld;
            public float MinY, MaxY;
        }

        internal sealed class ComputedVineData
        {
            public List<Vector3> Verts = new List<Vector3>();
            public List<Vector3> Norms = new List<Vector3>();
            public List<Vector2> Uvs = new List<Vector2>();
            public List<Vector4> WindUvs = new List<Vector4>();
            public List<Color> Cols = new List<Color>();
            public List<int> Indices = new List<int>();
            public List<Vector3> Samples = new List<Vector3>();
            public int HangingCount, CatenaryCount, ClimbingCount;
            public double ComputeMs;
        }

        internal struct BranchAnchor
        {
            public Vector3 Position;
            public Vector3 Normal;
            public Color Colour;
            public float WalkAway;
            public uint SortHash;
        }

        internal struct SteepTri
        {
            public Vector3 A, B, C, Normal, Centre;
            public Color Colour;
            public float Area;
            public float WalkAway;
            public uint SortHash;
        }

        internal struct HangingStrand
        {
            public Vector3 Top;
            public Vector3 ForkOffset; // zero at t=0 (always pinned on geometry), eases in smoothly for twin forks
            public float Length;
            public float Seed;
            public Color Colour;
        }

        internal struct CatenaryArc
        {
            public Vector3 Start, End;
            public float Sag;
            public float Seed;
            public Color Colour;
        }

        internal struct ClimbingVine
        {
            public List<Vector3> Points;
            public List<Vector3> Normals;
            public float Seed;
            public Color Colour;
        }

        private static readonly int VineAtlasId = Shader.PropertyToID("_FloraVineAtlas");
        private static readonly int MaxDistId = Shader.PropertyToID("_MaxDistance");
        private static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");
        private static readonly int VineTintId = Shader.PropertyToID("_VineTint");
        private static readonly int VineWindowId = Shader.PropertyToID("_VineWindow");
        private static readonly int VineGlowId = Shader.PropertyToID("_VineGlow");
        private static readonly int VineTexturedId = Shader.PropertyToID("_VineTextured");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int MaterialColourId = Shader.PropertyToID("_MaterialColour");
        private static readonly int EmissivenessId = Shader.PropertyToID("_Emissiveness");

        private readonly Material? _material;
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly List<Vector3> _samples = new List<Vector3>();
        private bool _atlasBound;
        private Mesh? _mesh;

        public int HangingCount { get; private set; }
        public int CatenaryCount { get; private set; }
        public int ClimbingCount { get; private set; }
        public int Total => HangingCount + CatenaryCount + ClimbingCount;
        public IReadOnlyList<Vector3> Samples => _samples;
        public int Triangles { get; private set; }
        public float MaxDistance { get; set; } = 380f;
        public double BuildMs { get; private set; }
        /// <summary>Lane B404: the region's restyle (rgb the room's crystal colour, w 1), or zero for the general green vines.</summary>
        public Vector4 Tint { get; set; }
        /// <summary>Lane B404 round 4: the room crystal texture the restyled strands wear (its material; null: the tint
        /// alone), the window of it they take and its brightest colour (the light through the crystal).</summary>
        public Material? SkinSource { get; set; }
        public Vector4 SkinWindow { get; set; } = new Vector4(0, 0, 1, 1);
        public Vector4 SkinGlow { get; set; }

        public FloraVines()
        {
            var shader = Resources.Load<Shader>("FloraVine");
            if (shader != null && shader.isSupported && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                _material = new Material(shader) { name = "FloraVine", hideFlags = HideFlags.HideAndDontSave };
                if (QualitySettings.antiAliasing > 1) _material.SetFloat(AlphaToMaskId, 1f);
            }
        }

        private void EnsureAtlas()
        {
            if (_atlasBound || _material == null) return;
            _material.SetTexture(VineAtlasId, FloraTextures.VineAtlas);
            _atlasBound = true;
        }

        /// <summary>
        /// Whether a room is a sheltered forest/woods/jungle with enough natural canopy to grow vines
        /// (never open beaches, urban harbours, towns, ships or interiors).
        /// </summary>
        internal static bool ShouldPopulate(string roomLevel, int plantTriangles, int tallCanopyCount)
        {
            if (plantTriangles < 1500) return false;
            string fam = FoliageWindTable.ExtractFamily(roomLevel);
            if (fam is "ptkl" or "luca" or "lchb" or "bltz" or "slik" or "swin" or "hiku" or "azit" or "bvyt" or "stbv" or "bsvr")
                return false;
            var wind = FoliageWindTable.ForRoom(roomLevel);
            // Sheltered woods & wooded valleys only (klyt, mcfr, guad, ikai, lmyt, genk, djyt, zkrn, nagi01/04), not open sunny beaches
            if (wind.Strength > .30f || wind.Strength <= .05f) return false;
            return tallCanopyCount >= 2 || plantTriangles >= 1800;
        }

        /// <summary>
        /// Minimum safe Y coordinate at world (x, z) so hanging vines never drop into the walk path's headroom,
        /// hit the ground, or dip into water.
        /// </summary>
        internal static float MinSafeHangingY(float x, float z, RoomMap.WalkGeometry? floor, float? waterLevel)
        {
            float minY = float.NegativeInfinity;
            if (floor != null)
            {
                var f = floor.SampleField(x, z);
                var r = floor.FieldRect;
                float dx = Mathf.Max(0f, Mathf.Max(r.x - x, x - (r.x + r.z)));
                float dz = Mathf.Max(0f, Mathf.Max(r.y - z, z - (r.y + r.w)));
                float away = f.x + Mathf.Sqrt(dx * dx + dz * dz);
                float t = Mathf.Clamp01((away - WalkPathClearRadius) / (WalkPathBlendRadius - WalkPathClearRadius));
                float clearance = Mathf.Lerp(WalkPathMinHeadroom, OffPathMinGroundClear, t);
                minY = f.y + clearance;
            }
            if (waterLevel is { } wl) minY = Mathf.Max(minY, wl + WaterMinClear);
            return minY;
        }

        internal static float SafeHangingLength(Vector3 top, float desiredLength, RoomMap.WalkGeometry? floor, float? waterLevel)
        {
            if (desiredLength < MinHangingLength) return 0f;
            float minY = MinSafeHangingY(top.x, top.z, floor, waterLevel);
            float avail = float.IsNegativeInfinity(minY) ? desiredLength : top.y - minY;
            if (avail < MinHangingLength) return 0f;
            return Mathf.Min(desiredLength, avail);
        }

        internal static bool TryFitCatenary(Vector3 a, Vector3 b, RoomMap.WalkGeometry? floor, float? waterLevel, out float sag)
        {
            sag = 0f;
            float dist = Vector3.Distance(a, b);
            if (dist < 24f || dist > 110f || Mathf.Abs(a.y - b.y) > 30f) return false;
            float targetSag = Mathf.Clamp(dist * .23f, 7f, 26f);
            float maxAllowedSag = targetSag;
            const int samples = 5;
            for (int k = 1; k < samples; k++)
            {
                float t = k / (float)samples;
                Vector3 chord = Vector3.Lerp(a, b, t);
                float minY = MinSafeHangingY(chord.x, chord.z, floor, waterLevel);
                if (float.IsNegativeInfinity(minY)) continue;
                float weight = 4f * t * (1f - t);
                float avail = (chord.y - minY) / Mathf.Max(weight, .1f);
                if (avail < maxAllowedSag) maxAllowedSag = avail;
            }
            if (maxAllowedSag < 5f) return false;
            sag = maxAllowedSag;
            return true;
        }

        internal static bool TryTraceClimbing(SteepTri start, Dictionary<(int, int, int), List<int>> grid,
            IReadOnlyList<SteepTri> tris, float cellSize, ref uint rng, out ClimbingVine vine, float maxSnapDist = 8f)
        {
            vine = default;
            var pts = new List<Vector3>(12);
            var nrms = new List<Vector3>(12);
            Vector3 cur = start.Centre + start.Normal * .35f;
            Vector3 curN = start.Normal;
            pts.Add(cur);
            nrms.Add(curN);

            int maxSteps = 6 + (int)(FloraRng.Next(ref rng) * 6f);
            float stepH = Mathf.Lerp(4.8f, 6.8f, FloraRng.Next(ref rng));
            float meanderAmp = Mathf.Lerp(1.1f, 2.4f, FloraRng.Next(ref rng));
            float meanderPhase = FloraRng.Next(ref rng) * 6.2831853f;
            float meanderDir = FloraRng.Next(ref rng) < .5f ? 1f : -1f;

            for (int s = 1; s <= maxSteps; s++)
            {
                Vector3 side = Vector3.Cross(Vector3.up, curN);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
                else side.Normalize();
                float lat = Mathf.Sin(s * .85f + meanderPhase) * meanderAmp * meanderDir;
                Vector3 probe = cur + Vector3.up * stepH + side * lat;
                if (!FindNearestSurface(probe, grid, tris, cellSize, maxSnapDist, out Vector3 hitPos, out Vector3 hitNorm))
                    break;
                if (hitPos.y <= cur.y + 1.5f) break;
                // Keep climbing vines hugging one continuous trunk/rock face — never bridge gaps across empty air
                float horizSq = (hitPos.x - cur.x) * (hitPos.x - cur.x) + (hitPos.z - cur.z) * (hitPos.z - cur.z);
                if (horizSq > 4.5f * 4.5f || Vector3.Dot(curN, hitNorm) < .35f) break;
                cur = hitPos + hitNorm * .35f;
                curN = hitNorm;
                pts.Add(cur);
                nrms.Add(curN);
            }
            if (pts.Count < 4) return false;
            vine = new ClimbingVine { Points = pts, Normals = nrms, Seed = FloraRng.Next(ref rng), Colour = start.Colour };
            return true;
        }

        /// <summary>Pure worker-thread vine placement &amp; geometry generation (zero Unity object calls).</summary>
        internal static ComputedVineData? ComputeData(string roomLevel, IReadOnlyList<ExtractedVinePart> parts,
            int plantTriangles, int tallCanopyCount, RoomMap.WalkGeometry? floor, float? waterLevel,
            bool highQuality, Func<Vector3, bool>? groundSupport = null)
        {
            var sw = Stopwatch.StartNew();
            if (parts == null || parts.Count == 0 || !ShouldPopulate(roomLevel, plantTriangles, tallCanopyCount))
                return null;

            var branchAnchors = new List<BranchAnchor>();
            var steepTris = new List<SteepTri>();
            CollectGeometry(parts, floor, waterLevel, branchAnchors, steepTris);

            const float cellSize = 18f;
            var steepGrid = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < steepTris.Count; i++)
            {
                var c = steepTris[i].Centre;
                var key = (Mathf.FloorToInt(c.x / cellSize), Mathf.FloorToInt(c.y / cellSize), Mathf.FloorToInt(c.z / cellSize));
                if (!steepGrid.TryGetValue(key, out var bucket)) steepGrid[key] = bucket = new List<int>(8);
                bucket.Add(i);
            }

            int maxHanging = highQuality ? 210 : 100;
            int maxCatenary = highQuality ? 52 : 24;
            int maxClimbing = highQuality ? 140 : 65;

            // Distribute vines evenly across the entire room (walk-path vicinity first, then outer woods)
            // instead of mesh order, so large forest maps never exhaust the cap before reaching the entrance clearing.
            branchAnchors.Sort((a, b) =>
            {
                int ba = a.WalkAway <= 95f ? 0 : 1;
                int bb = b.WalkAway <= 95f ? 0 : 1;
                int cmp = ba.CompareTo(bb);
                return cmp != 0 ? cmp : a.SortHash.CompareTo(b.SortHash);
            });

            var climbingCandidates = new List<int>(steepTris.Count);
            for (int i = 0; i < steepTris.Count; i++) climbingCandidates.Add(i);
            climbingCandidates.Sort((ia, ib) =>
            {
                var a = steepTris[ia];
                var b = steepTris[ib];
                int ba = a.WalkAway <= 80f ? 0 : 1;
                int bb = b.WalkAway <= 80f ? 0 : 1;
                int cmp = ba.CompareTo(bb);
                return cmp != 0 ? cmp : a.SortHash.CompareTo(b.SortHash);
            });

            var hanging = new List<HangingStrand>(maxHanging);
            var catenaries = new List<CatenaryArc>(maxCatenary);
            var climbing = new List<ClimbingVine>(maxClimbing);

            PlaceHangingAndCatenaries(branchAnchors, floor, waterLevel, maxHanging, maxCatenary, hanging, catenaries);
            PlaceClimbing(steepTris, climbingCandidates, steepGrid, cellSize, floor, waterLevel, maxClimbing, groundSupport, climbing);

            if (hanging.Count + catenaries.Count + climbing.Count == 0) return null;
            var data = BuildGeometryArrays(hanging, catenaries, climbing, highQuality);
            data.ComputeMs = sw.Elapsed.TotalMilliseconds;
            return data;
        }

        /// <summary>Main-thread upload of precomputed vine mesh arrays (single Mesh, ~0.2 ms).</summary>
        public void ApplyData(ComputedVineData? data)
        {
            Clear();
            if (data == null || data.Indices.Count == 0) return;
            var sw = Stopwatch.StartNew();
            EnsureAtlas();
            var mesh = new Mesh { name = "FloraVines", hideFlags = HideFlags.HideAndDontSave };
            if (data.Verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(data.Verts);
            mesh.SetNormals(data.Norms);
            mesh.SetUVs(0, data.Uvs);
            mesh.SetUVs(1, data.WindUvs);
            mesh.SetColors(data.Cols);
            mesh.SetIndices(data.Indices, MeshTopology.Triangles, 0, calculateBounds: true);
            mesh.UploadMeshData(true);
            _mesh = mesh;
            _samples.AddRange(data.Samples);
            HangingCount = data.HangingCount;
            CatenaryCount = data.CatenaryCount;
            ClimbingCount = data.ClimbingCount;
            Triangles = data.Indices.Count / 3;
            BuildMs = sw.Elapsed.TotalMilliseconds;
        }

        private static void CollectGeometry(IReadOnlyList<ExtractedVinePart> parts,
            RoomMap.WalkGeometry? floor, float? waterLevel,
            List<BranchAnchor> branchAnchors, List<SteepTri> steepTris)
        {
            var anchorCells = new HashSet<(int, int, int)>();
            for (int pi = 0; pi < parts.Count; pi++)
            {
                var p = parts[pi];
                if (p.MaxY - p.MinY > MaxSkyPartHeight || p.Verts.Length == 0) continue;
                bool hasNorm = p.Norms.Length == p.Verts.Length;
                bool hasCol = p.Cols.Length == p.Verts.Length;
                var toWorld = p.ToWorld;
                var nm = toWorld.inverse.transpose;
                bool flipDet = toWorld.determinant < 0f;

                for (int si = 0; si < p.Submeshes.Count; si++)
                {
                    var sub = p.Submeshes[si];
                    var tris = sub.Tris;
                    var matCol = sub.MaterialColour;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        var va = toWorld.MultiplyPoint3x4(p.Verts[i0]);
                        var vb = toWorld.MultiplyPoint3x4(p.Verts[i1]);
                        var vc = toWorld.MultiplyPoint3x4(p.Verts[i2]);
                        var centre = (va + vb + vc) * (1f / 3f);

                        float floorY = 0f, away = 0f;
                        if (floor != null)
                        {
                            var f = floor.SampleField(centre.x, centre.z);
                            var fr = floor.FieldRect;
                            float dx = Mathf.Max(0f, Mathf.Max(fr.x - centre.x, centre.x - (fr.x + fr.z)));
                            float dz = Mathf.Max(0f, Mathf.Max(fr.y - centre.z, centre.z - (fr.y + fr.w)));
                            away = f.x + Mathf.Sqrt(dx * dx + dz * dz);
                            floorY = f.y;
                            if (away > 180f || centre.y < floorY - 30f || centre.y > floorY + 230f) continue;
                        }
                        if (waterLevel is { } wl && centre.y < wl + 2f) continue;

                        var cross = Vector3.Cross(vb - va, vc - va);
                        float mag = cross.magnitude;
                        if (mag < 1e-3f) continue;
                        var n = cross / mag;
                        if (hasNorm)
                        {
                            var vn = nm.MultiplyVector(p.Norms[i0] + p.Norms[i1] + p.Norms[i2]);
                            if (Vector3.Dot(vn, n) < 0f) n = -n;
                        }
                        else if (flipDet) n = -n;

                        Color lit = hasCol ? (p.Cols[i0] + p.Cols[i1] + p.Cols[i2]) * (1f / 3f) : Color.white;
                        lit = new Color(
                            Mathf.Clamp(lit.r * matCol.x, .18f, 1.1f),
                            Mathf.Clamp(lit.g * matCol.y, .20f, 1.1f),
                            Mathf.Clamp(lit.b * matCol.z, .14f, 1.1f), 1f);

                        float relY = floor != null ? centre.y - floorY : centre.y;
                        if (sub.IsFoliage)
                        {
                            if (relY >= 40f && relY <= 200f && mag >= 6f)
                            {
                                var cell = (Mathf.FloorToInt(centre.x * .08f), Mathf.FloorToInt(centre.y * .08f), Mathf.FloorToInt(centre.z * .08f));
                                if (anchorCells.Add(cell))
                                    branchAnchors.Add(new BranchAnchor
                                    {
                                        Position = centre + Vector3.up * .8f,
                                        Normal = Vector3.down,
                                        Colour = lit,
                                        WalkAway = away,
                                        SortHash = FloraRng.SeedAt(centre, 409),
                                    });
                            }
                            continue;
                        }

                        if (n.y < -.25f && relY >= 38f && relY <= 210f && mag >= 2f)
                        {
                            var cell = (Mathf.FloorToInt(centre.x * .09f), Mathf.FloorToInt(centre.y * .09f), Mathf.FloorToInt(centre.z * .09f));
                            if (anchorCells.Add(cell))
                                branchAnchors.Add(new BranchAnchor
                                {
                                    Position = centre - n * .5f,
                                    Normal = n,
                                    Colour = lit,
                                    WalkAway = away,
                                    SortHash = FloraRng.SeedAt(centre, 419),
                                });
                        }
                        else if (Mathf.Abs(n.y) < .40f && relY >= -10f && relY <= 170f && mag >= 3f)
                        {
                            steepTris.Add(new SteepTri
                            {
                                A = va, B = vb, C = vc, Normal = n, Centre = centre,
                                Colour = lit, Area = mag * .5f,
                                WalkAway = away,
                                SortHash = FloraRng.SeedAt(centre, 431),
                            });
                        }
                    }
                }
            }
        }

        private static void PlaceHangingAndCatenaries(IReadOnlyList<BranchAnchor> anchors, RoomMap.WalkGeometry? floor,
            float? waterLevel, int maxHanging, int maxCatenary, List<HangingStrand> hanging, List<CatenaryArc> catenaries)
        {
            if (anchors.Count == 0) return;

            var usedCat = new HashSet<int>();
            int step = Mathf.Max(1, anchors.Count / 220);
            for (int i = 0; i < anchors.Count && catenaries.Count < maxCatenary; i += step)
            {
                if (usedCat.Contains(i)) continue;
                var a = anchors[i];
                uint rng = FloraRng.SeedAt(a.Position, i + 911);
                if (FloraRng.Next(ref rng) > .48f) continue;

                int bestJ = -1;
                float bestScore = float.MaxValue;
                for (int j = i + 1; j < anchors.Count && j < i + 180; j++)
                {
                    if (usedCat.Contains(j)) continue;
                    var b = anchors[j];
                    float d = Vector3.Distance(a.Position, b.Position);
                    if (d < 28f || d > 98f || Mathf.Abs(a.Position.y - b.Position.y) > 26f) continue;
                    float score = Mathf.Abs(d - 54f);
                    if (score < bestScore) { bestScore = score; bestJ = j; }
                }
                if (bestJ >= 0 && TryFitCatenary(a.Position, anchors[bestJ].Position, floor, waterLevel, out float sag))
                {
                    usedCat.Add(i);
                    usedCat.Add(bestJ);
                    catenaries.Add(new CatenaryArc
                    {
                        Start = a.Position,
                        End = anchors[bestJ].Position,
                        Sag = sag,
                        Seed = FloraRng.Next(ref rng),
                        Colour = (a.Colour + anchors[bestJ].Colour) * .5f,
                    });
                }
            }

            var clusterSeen = new HashSet<(int, int)>();
            for (int i = 0; i < anchors.Count && hanging.Count < maxHanging; i++)
            {
                var a = anchors[i];
                uint rng = FloraRng.SeedAt(a.Position, i + 317);
                if (FloraRng.Next(ref rng) > .58f) continue;
                var key = (Mathf.FloorToInt(a.Position.x * .06f), Mathf.FloorToInt(a.Position.z * .06f));
                if (!clusterSeen.Add(key)) continue;

                float desired = Mathf.Lerp(18f, 54f, FloraRng.Next(ref rng));
                float len = SafeHangingLength(a.Position, desired, floor, waterLevel);
                if (len < MinHangingLength) continue;
                hanging.Add(new HangingStrand { Top = a.Position, ForkOffset = Vector3.zero, Length = len, Seed = FloraRng.Next(ref rng), Colour = a.Colour });

                // Forked twin strand anchored at the exact same branch knot (never offset into empty air at t=0)
                if (hanging.Count < maxHanging && FloraRng.Next(ref rng) < .45f)
                {
                    float ang = FloraRng.Next(ref rng) * 6.2831853f;
                    Vector3 fork = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * Mathf.Lerp(1.2f, 2.2f, FloraRng.Next(ref rng));
                    float len2 = SafeHangingLength(a.Position + fork, len * Mathf.Lerp(.55f, .86f, FloraRng.Next(ref rng)), floor, waterLevel);
                    if (len2 >= MinHangingLength)
                        hanging.Add(new HangingStrand { Top = a.Position, ForkOffset = fork, Length = len2, Seed = FloraRng.Next(ref rng), Colour = a.Colour });
                }
            }
        }

        private static void PlaceClimbing(IReadOnlyList<SteepTri> tris, IReadOnlyList<int> order,
            Dictionary<(int, int, int), List<int>> grid, float cellSize, RoomMap.WalkGeometry? floor,
            float? waterLevel, int maxClimbing, Func<Vector3, bool>? groundSupport, List<ClimbingVine> climbing)
        {
            if (tris.Count == 0) return;
            var seenBase = new HashSet<(int, int)>();
            for (int oi = 0; oi < order.Count && climbing.Count < maxClimbing; oi++)
            {
                int i = order[oi];
                var tri = tris[i];
                if (tri.Area < 4f) continue;
                if (floor != null)
                {
                    var f = floor.SampleField(tri.Centre.x, tri.Centre.z);
                    float relY = tri.Centre.y - f.y;
                    if (relY < -4f || relY > 32f || f.x < 2.5f || f.x > 135f) continue;
                }
                if (waterLevel is { } wl && tri.Centre.y < wl + 4f) continue;
                if (groundSupport != null && !groundSupport(tri.Centre)) continue;

                var cell = (Mathf.FloorToInt(tri.Centre.x * .055f), Mathf.FloorToInt(tri.Centre.z * .055f));
                if (!seenBase.Add(cell)) continue;
                uint rng = FloraRng.SeedAt(tri.Centre, i + 613);
                if (FloraRng.Next(ref rng) > .65f) continue;

                if (TryTraceClimbing(tri, grid, tris, cellSize, ref rng, out var vine))
                    climbing.Add(vine);
            }
        }

        private static bool FindNearestSurface(Vector3 probe, Dictionary<(int, int, int), List<int>> grid,
            IReadOnlyList<SteepTri> tris, float cellSize, float maxDist, out Vector3 closestPoint, out Vector3 closestNormal)
        {
            closestPoint = probe;
            closestNormal = Vector3.forward;
            float bestSq = maxDist * maxDist;
            bool found = false;
            int cx = Mathf.FloorToInt(probe.x / cellSize);
            int cy = Mathf.FloorToInt(probe.y / cellSize);
            int cz = Mathf.FloorToInt(probe.z / cellSize);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var bucket)) continue;
                        for (int k = 0; k < bucket.Count; k++)
                        {
                            var tr = tris[bucket[k]];
                            Vector3 cp = ClosestPointOnTriangle(probe, tr.A, tr.B, tr.C);
                            float sq = (cp - probe).sqrMagnitude;
                            if (sq < bestSq)
                            {
                                bestSq = sq;
                                closestPoint = cp;
                                closestNormal = tr.Normal;
                                found = true;
                            }
                        }
                    }
            return found;
        }

        private static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float denom = 1f / Mathf.Max(va + vb + vc, 1e-6f);
            float v = vb * denom, w = vc * denom;
            return a + ab * v + ac * w;
        }

        private static ComputedVineData BuildGeometryArrays(IReadOnlyList<HangingStrand> hanging, IReadOnlyList<CatenaryArc> catenaries,
            IReadOnlyList<ClimbingVine> climbing, bool highQuality)
        {
            var data = new ComputedVineData
            {
                HangingCount = hanging.Count,
                CatenaryCount = catenaries.Count,
                ClimbingCount = climbing.Count,
            };
            var pts = new List<Vector3>(12);
            var nrms = new List<Vector3>(12);
            var weights = new List<float>(12);

            for (int i = 0; i < hanging.Count; i++)
            {
                var h = hanging[i];
                pts.Clear(); nrms.Clear(); weights.Clear();
                int segs = Mathf.Clamp(Mathf.RoundToInt(h.Length / 6.5f), 3, highQuality ? 8 : 5);
                float ang0 = h.Seed * 6.2831853f;
                for (int s = 0; s <= segs; s++)
                {
                    float t = s / (float)segs;
                    float wiggle = Mathf.Sin(t * 7.5f + ang0) * .45f * t;
                    float forkEase = 1f - (1f - t) * (1f - t);
                    pts.Add(h.Top + h.ForkOffset * forkEase + new Vector3(Mathf.Cos(ang0) * wiggle, -h.Length * t, Mathf.Sin(ang0) * wiggle));
                    nrms.Add(new Vector3(Mathf.Cos(ang0 + s * 1.1f), .15f, Mathf.Sin(ang0 + s * 1.1f)).normalized);
                    weights.Add(Mathf.Pow(t, 1.5f));
                }
                float amp = Mathf.Clamp(h.Length * .045f, .35f, 1.35f);
                AppendVineRibbonAndLeaves(pts, nrms, weights, h.Seed, amp, h.Colour, .34f, false, highQuality,
                    data.Verts, data.Norms, data.Uvs, data.WindUvs, data.Cols, data.Indices);
                data.Samples.Add(h.Top - Vector3.up * (h.Length * .45f));
            }

            for (int i = 0; i < catenaries.Count; i++)
            {
                var c = catenaries[i];
                pts.Clear(); nrms.Clear(); weights.Clear();
                int segs = highQuality ? 8 : 6;
                for (int s = 0; s <= segs; s++)
                {
                    float t = s / (float)segs;
                    float drop = 4f * t * (1f - t) * c.Sag;
                    pts.Add(Vector3.Lerp(c.Start, c.End, t) - Vector3.up * drop);
                    nrms.Add(Vector3.down);
                    weights.Add(Mathf.Sin(t * Mathf.PI));
                }
                float amp = Mathf.Clamp(c.Sag * .06f, .35f, 1.15f);
                AppendVineRibbonAndLeaves(pts, nrms, weights, c.Seed, amp, c.Colour, .38f, false, highQuality,
                    data.Verts, data.Norms, data.Uvs, data.WindUvs, data.Cols, data.Indices);
                data.Samples.Add((c.Start + c.End) * .5f - Vector3.up * c.Sag);
            }

            for (int i = 0; i < climbing.Count; i++)
            {
                var cl = climbing[i];
                weights.Clear();
                for (int s = 0; s < cl.Points.Count; s++) weights.Add(0f);
                AppendVineRibbonAndLeaves(cl.Points, cl.Normals, weights, cl.Seed, .30f, cl.Colour, .32f, true, highQuality,
                    data.Verts, data.Norms, data.Uvs, data.WindUvs, data.Cols, data.Indices);
                if (cl.Points.Count > 0) data.Samples.Add(cl.Points[cl.Points.Count / 2]);
            }

            return data;
        }

        private static void AppendVineRibbonAndLeaves(List<Vector3> pts, List<Vector3> nrms, List<float> weights,
            float seed, float amplitude, Color colour, float baseHalfWidth, bool climbing, bool highQuality,
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<Vector4> windUv, List<Color> cols, List<int> idx)
        {
            if (pts.Count < 2) return;
            for (int plane = 0; plane < 2; plane++)
            {
                int bStart = verts.Count;
                for (int s = 0; s < pts.Count; s++)
                {
                    float t = s / (float)(pts.Count - 1);
                    Vector3 tan = s == 0 ? (pts[1] - pts[0]) : (s == pts.Count - 1 ? (pts[s] - pts[s - 1]) : (pts[s + 1] - pts[s - 1]));
                    if (tan.sqrMagnitude < 1e-6f) tan = Vector3.down;
                    else tan.Normalize();
                    Vector3 refN = nrms[s].sqrMagnitude > 1e-4f ? nrms[s].normalized : Vector3.forward;
                    Vector3 sideA = Vector3.Cross(tan, refN);
                    if (sideA.sqrMagnitude < 1e-4f) sideA = Vector3.Cross(tan, Vector3.right);
                    if (sideA.sqrMagnitude < 1e-4f) sideA = Vector3.Cross(tan, Vector3.forward);
                    sideA.Normalize();
                    Vector3 sideB = Vector3.Cross(tan, sideA).normalized;
                    Vector3 across = plane == 0 ? sideA : sideB;
                    Vector3 nOut = plane == 0 ? sideB : sideA;
                    float hw = baseHalfWidth * Mathf.Lerp(1.0f, .42f, t);
                    float w = weights[s];
                    float ao = Mathf.Lerp(.75f, 1.0f, t);
                    var col = new Color(colour.r, colour.g, colour.b, ao);
                    verts.Add(pts[s] - across * hw);
                    verts.Add(pts[s] + across * hw);
                    norms.Add(nOut);
                    norms.Add(nOut);
                    uvs.Add(new Vector2(.24f, t));
                    uvs.Add(new Vector2(.26f, t));
                    windUv.Add(new Vector4(w, seed, amplitude, 1f));
                    windUv.Add(new Vector4(w, seed, amplitude, 1f));
                    cols.Add(col);
                    cols.Add(col);
                }
                for (int s = 0; s < pts.Count - 1; s++)
                {
                    int a = bStart + s * 2, c = a + 2;
                    idx.Add(a); idx.Add(c); idx.Add(a + 1);
                    idx.Add(a + 1); idx.Add(c); idx.Add(c + 1);
                }
            }

            uint rng = FloraRng.SeedAt(pts[0], Mathf.RoundToInt(seed * 9973f) + 17);
            int leafStride = highQuality ? 1 : 2;
            float uMin = climbing ? .51f : .01f;
            float uMax = climbing ? .99f : .49f;
            for (int s = 0; s < pts.Count - 1; s += leafStride)
            {
                Vector3 p0 = pts[s], p1 = pts[s + 1];
                Vector3 tan = p1 - p0;
                float segLen = tan.magnitude;
                if (segLen < .5f) continue;
                tan /= segLen;
                float wMid = (weights[s] + weights[s + 1]) * .5f;
                Vector3 surfN = nrms[s].sqrMagnitude > 1e-4f ? nrms[s].normalized : Vector3.forward;

                int cards = climbing ? 1 : (highQuality ? 2 : 1);
                for (int c = 0; c < cards; c++)
                {
                    float cardLen = climbing
                        ? Mathf.Clamp(segLen * Mathf.Lerp(.60f, .86f, FloraRng.Next(ref rng)), 1.9f, 3.4f)
                        : Mathf.Clamp(segLen * Mathf.Lerp(.78f, 1.12f, FloraRng.Next(ref rng)), 2.4f, 4.6f);
                    float cardHalfW = cardLen * (climbing ? .50f : .48f);
                    Vector3 root = Vector3.Lerp(p0, p1, c == 0 ? .25f : .68f);
                    Vector3 across, forward, cardN;
                    if (climbing)
                    {
                        Vector3 side = Vector3.Cross(tan, surfN);
                        if (side.sqrMagnitude < 1e-4f) side = Vector3.right; else side.Normalize();
                        float sign = (s % 2 == 0) ? 1f : -1f;
                        forward = (tan * .55f + side * (.70f * sign) + surfN * .25f).normalized;
                        across = Vector3.Cross(surfN, forward);
                        if (across.sqrMagnitude < 1e-4f) across = side; else across.Normalize();
                        cardN = surfN;
                    }
                    else
                    {
                        float yaw = seed * 6.2831853f + (s * 2.399963f) + c * 1.57f;
                        Vector3 radial = new Vector3(Mathf.Cos(yaw), -.18f, Mathf.Sin(yaw)).normalized;
                        forward = (tan * .80f + radial * .50f).normalized;
                        across = Vector3.Cross(forward, radial);
                        if (across.sqrMagnitude < 1e-4f) across = Vector3.right; else across.Normalize();
                        cardN = Vector3.Cross(across, forward).normalized;
                    }
                    float tipW = climbing ? .22f : Mathf.Clamp01(wMid + .18f);
                    int b = verts.Count;
                    Vector3 tip = root + forward * cardLen;
                    verts.Add(root - across * cardHalfW);
                    verts.Add(root + across * cardHalfW);
                    verts.Add(tip - across * cardHalfW);
                    verts.Add(tip + across * cardHalfW);
                    for (int k = 0; k < 4; k++) norms.Add(cardN);
                    uvs.Add(new Vector2(uMin, .02f)); uvs.Add(new Vector2(uMax, .02f));
                    uvs.Add(new Vector2(uMin, .98f)); uvs.Add(new Vector2(uMax, .98f));
                    windUv.Add(new Vector4(wMid, seed, amplitude, 0f));
                    windUv.Add(new Vector4(wMid, seed, amplitude, 0f));
                    windUv.Add(new Vector4(tipW, seed, amplitude, 0f));
                    windUv.Add(new Vector4(tipW, seed, amplitude, 0f));
                    float shade = Mathf.Lerp(.82f, 1.08f, FloraRng.Next(ref rng));
                    var colRoot = new Color(colour.r * shade, colour.g * shade, colour.b * shade, .86f);
                    var colTip = new Color(colour.r * shade, colour.g * shade, colour.b * shade, 1.04f);
                    cols.Add(colRoot); cols.Add(colRoot);
                    cols.Add(colTip); cols.Add(colTip);
                    idx.Add(b); idx.Add(b + 2); idx.Add(b + 1);
                    idx.Add(b + 1); idx.Add(b + 2); idx.Add(b + 3);
                }
            }
        }

        public void QueueDraws(FloraDrawPass pass)
        {
            if (_mesh == null || _material == null || Total == 0) return;
            _block.SetFloat(MaxDistId, Mathf.Max(MaxDistance, 1f));
            _block.SetVector(VineTintId, Tint);
            var src = Tint.w > .5f ? SkinSource : null;
            var tex = src != null && src.HasProperty(TexId) ? src.GetTexture(TexId) : null;
            _block.SetTexture(TexId, tex != null ? tex : Texture2D.whiteTexture);
            _block.SetFloat(VineTexturedId, tex != null ? 1f : 0f);
            _block.SetVector(VineWindowId, SkinWindow);
            _block.SetVector(VineGlowId, SkinGlow.w > 0f ? SkinGlow : new Vector4(Tint.x, Tint.y, Tint.z, 1f));
            _block.SetVector(MaterialColourId, src != null && src.HasProperty(MaterialColourId) ? src.GetVector(MaterialColourId) : Vector4.one);
            _block.SetVector(EmissivenessId, src != null && src.HasProperty(EmissivenessId) ? src.GetVector(EmissivenessId) : Vector4.zero);
            pass.AddMesh(_mesh, _material, _block);
        }

        public void Clear()
        {
            if (_mesh != null) { CoreUtils.Destroy(_mesh); _mesh = null; }
            _samples.Clear();
            HangingCount = CatenaryCount = ClimbingCount = Triangles = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_material != null) CoreUtils.Destroy(_material);
        }
    }
}
