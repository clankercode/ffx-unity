#nullable enable
// FFXU (lane B578, moonflow-flora): the Moonflow flora set. The Moonflow's own plants (its lily pads, moonflow blossoms,
// reeds in the shallows and the undergrowth on its banks) are the game's cut cards; this set grows more of exactly those,
// copied from the room itself: each copy is one of the room's own plant islands (its triangles, texture, baked light and
// material), turned, sized a little and set down near another of its kind (a lily beside the room's lilies on its still
// water, a bank plant beside the room's bank plants on solid ground off the walk). No new art, so nothing that does not
// belong to the region. The copies sway as the plant they copy does (the still-water profile on the water: lane B578's
// FoliageRules.StillWaterProfile). Remastered only and visual only: no collider, walk mesh or game state.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    internal sealed class FloraMoonflow : IDisposable
    {
        /// <summary>
        /// The Moonflow looks. Native: the region's own plants grown fuller (water and banks), no generated ferns or
        /// generated bushes. Lush: twice as many copies, and the generated meadow clumps kept. Field: no copies; only the
        /// generic flora without ferns (the open-field rules). The gallery compares them (<c>--moonflow-look=</c>).
        /// </summary>
        internal enum MoonflowLook { Native = 0, Lush = 1, Field = 2 }

        internal static readonly MoonflowLook Look = ParseLook(GameSettings.Arg("moonflow-look"));

        internal static MoonflowLook ParseLook(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
        {
            "lush" => MoonflowLook.Lush,
            "field" => MoonflowLook.Field,
            _ => MoonflowLook.Native,
        };

        /// <summary>Whether the generated (generic) bushes grow in a Moonflow room in this look.</summary>
        internal static bool GeneratedBushes(MoonflowLook look) => look != MoonflowLook.Native;

        /// <summary>Copies per donor island on the water and on the banks, at high quality (low takes half).</summary>
        internal static (float Water, float Bank) Rates(MoonflowLook look) => look switch
        {
            MoonflowLook.Native => (1f, .75f),
            MoonflowLook.Lush => (2f, 1.5f),
            _ => (0f, 0f),
        };

        // ---- donors -------------------------------------------------------------------------------------------------

        internal enum Role { None = 0, Water = 1, Bank = 2 }

        /// <summary>A plant island bigger than this is a tree, a hedge or a wall of leaves: never copied.</summary>
        internal const int MaxDonorTriangles = 48;
        /// <summary>The tallest (world units) a donor may be: lilies, blossoms, reeds and undergrowth, not trees.</summary>
        internal const float MaxDonorHeight = 25f;
        /// <summary>A bank donor's least height (a flat leaf on the ground is ground cover, not a plant to repeat).</summary>
        internal const float MinBankHeight = 2f;
        /// <summary>A bank donor's widest spread.</summary>
        internal const float MaxBankWidth = 30f;

        /// <summary>
        /// What a plant island of the room is to this set: a water plant (it floats on or stands in the room's still
        /// water: <see cref="FoliageRules.IsStillWaterPlant"/>), a bank plant (a small grass or leaf plant above the
        /// water), or none (a tree, a big card, anything with many triangles).
        /// </summary>
        internal static Role ClassifyIsland(Vector3 min, Vector3 max, int triangles, FoliageKind kind, float? waterLevel, Rect waterArea)
        {
            if (triangles <= 0 || triangles > MaxDonorTriangles) return Role.None;
            float height = max.y - min.y, width = Mathf.Max(max.x - min.x, max.z - min.z);
            if (height > MaxDonorHeight) return Role.None;
            var xz = new Vector2((min.x + max.x) * .5f, (min.z + max.z) * .5f);
            if (FoliageRules.IsStillWaterPlant(min.y, max.y, xz, waterLevel, waterArea)) return Role.Water;
            if (kind is not (FoliageKind.Grass or FoliageKind.Leaf)) return Role.None;
            if (height < MinBankHeight || width > MaxBankWidth) return Role.None;
            if (waterLevel is { } wl && waterArea.Contains(xz) && min.y <= wl + FloraGroundSupport.MinAboveWater) return Role.None;
            return Role.Bank;
        }

        /// <summary>One plant island of the room, in world space, with its own vertex data and sway weights.</summary>
        internal sealed class Donor
        {
            public int MaterialIndex;
            public Role Role;
            public Vector3[] Vertices = Array.Empty<Vector3>();
            public Vector3[]? Normals;
            public Vector2[]? Uv0, Uv1;
            public Color[]? Colours;
            public Vector4[]? Weights;
            public int[] Triangles = Array.Empty<int>();
            /// <summary>Its foot: the middle of its footprint at its lowest point.</summary>
            public Vector3 Foot;
        }

        /// <summary>
        /// Worker: the plant islands of one submesh (welded by position, joined by triangle), each given its role; the
        /// water and bank ones are added to <paramref name="into"/> in world space with their sway weights.
        /// </summary>
        internal static void CollectDonors(Vector3[] vertices, Vector3[]? normals, Vector2[]? uv0, Vector2[]? uv1, Color[]? colours,
            int[] triangles, Vector4[]? weights, Matrix4x4 toWorld, int materialIndex, FoliageKind kind, float? waterLevel,
            Rect waterArea, List<Donor> into, int maxDonors = 4000)
        {
            int count = vertices.Length;
            if (count == 0 || triangles.Length < 3 || into.Count >= maxDonors) return;
            var parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            var used = new bool[count];
            foreach (int t in triangles) if (t >= 0 && t < count) used[t] = true;
            var welded = new Dictionary<(int, int, int), int>();
            for (int i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                var p = vertices[i];
                var key = (Mathf.RoundToInt(p.x * 1000), Mathf.RoundToInt(p.y * 1000), Mathf.RoundToInt(p.z * 1000));
                if (welded.TryGetValue(key, out int other)) Join(i, other); else welded.Add(key, i);
            }
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                if ((uint)a >= count || (uint)b >= count || (uint)c >= count) continue;
                Join(a, b); Join(b, c);
            }
            var tris = new Dictionary<int, List<int>>();
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t];
                if ((uint)a >= count || (uint)triangles[t + 1] >= count || (uint)triangles[t + 2] >= count) continue;
                int root = Find(a);
                if (!tris.TryGetValue(root, out var list)) tris[root] = list = new List<int>();
                list.Add(t);
            }
            var local = new Dictionary<int, int>();
            foreach (var kv in tris)
            {
                if (into.Count >= maxDonors) return;
                int triCount = kv.Value.Count;
                if (triCount > MaxDonorTriangles) continue;
                local.Clear();
                var world = new List<Vector3>();
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = -min;
                foreach (int t in kv.Value)
                    for (int k = 0; k < 3; k++)
                    {
                        int v = triangles[t + k];
                        if (local.ContainsKey(v)) continue;
                        local[v] = world.Count;
                        var w = toWorld.MultiplyPoint3x4(vertices[v]);
                        world.Add(w);
                        min = Vector3.Min(min, w);
                        max = Vector3.Max(max, w);
                    }
                var role = ClassifyIsland(min, max, triCount, kind, waterLevel, waterArea);
                if (role == Role.None) continue;
                int n = world.Count;
                var d = new Donor
                {
                    MaterialIndex = materialIndex,
                    Role = role,
                    Vertices = world.ToArray(),
                    Normals = normals != null && normals.Length == count ? new Vector3[n] : null,
                    Uv0 = uv0 != null && uv0.Length == count ? new Vector2[n] : null,
                    Uv1 = uv1 != null && uv1.Length == count ? new Vector2[n] : null,
                    Colours = colours != null && colours.Length == count ? new Color[n] : null,
                    Weights = weights != null && weights.Length == count ? new Vector4[n] : null,
                    Triangles = new int[triCount * 3],
                    Foot = new Vector3((min.x + max.x) * .5f, min.y, (min.z + max.z) * .5f),
                };
                foreach (var lv in local)
                {
                    int src = lv.Key, dst = lv.Value;
                    if (d.Normals != null) d.Normals[dst] = toWorld.MultiplyVector(normals![src]).normalized;
                    if (d.Uv0 != null) d.Uv0[dst] = uv0![src];
                    if (d.Uv1 != null) d.Uv1[dst] = uv1![src];
                    if (d.Colours != null) d.Colours[dst] = colours![src];
                    if (d.Weights != null) d.Weights[dst] = weights![src];
                }
                int ti = 0;
                foreach (int t in kv.Value)
                    for (int k = 0; k < 3; k++) d.Triangles[ti++] = local[triangles[t + k]];
                into.Add(d);
            }
        }

        // ---- placement ----------------------------------------------------------------------------------------------

        /// <summary>Copies stay this far (world units) off the walked floor.</summary>
        internal const float MinFromWalk = 8f;
        /// <summary>A copy is set down this far (world units) from the donor of its kind it grows beside.</summary>
        internal const float MinOffset = 5f, MaxOffset = 32f;
        /// <summary>Bank copies grow no further than this from the walked floor (where they are seen).</summary>
        internal const float MaxBankFromWalk = 70f;
        /// <summary>Water copies grow no further than this from the walked floor.</summary>
        internal const float MaxWaterFromWalk = 320f;
        /// <summary>One plant (copy or the room's own) per cell of this size (world units).</summary>
        internal const float WaterCell = 4f, BankCell = 5f;
        internal const int HighMaxCopies = 2400, LowMaxCopies = 900, MaxVertices = 200000;

        /// <summary>The worker's answers about a point: water at it, ground under it, its distance from the walk.</summary>
        internal struct Site
        {
            /// <summary>The point (a foot at the donor's height) lies on the room's water, with no ground above it.</summary>
            public Func<Vector3, bool> OnWater;
            /// <summary>The solid ground's height near a point (not water), or null.</summary>
            public Func<Vector3, float?> Ground;
            /// <summary>World units from the walked floor.</summary>
            public Func<Vector3, float> FromWalk;
        }

        internal sealed class Group
        {
            public int MaterialIndex;
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uv0 = new List<Vector2>();
            public readonly List<Vector2> Uv1 = new List<Vector2>();
            public readonly List<Color> Colours = new List<Color>();
            public readonly List<Vector4> Weights = new List<Vector4>();
            public readonly List<int> Triangles = new List<int>();
            public Bounds Bounds;
            public bool HasBounds;
        }

        internal sealed class BuiltData
        {
            public readonly List<Group> Groups = new List<Group>();
            public int WaterDonors, BankDonors, WaterCopies, BankCopies, Triangles, OneOffs;
            public string Log = "";
        }

        /// <summary>
        /// Worker-thread placement: copies of the room's water and bank plants, each beside another of its role, turned
        /// and sized a little, on water or solid ground off the walk, one per cell. Deterministic for a room (seed).
        /// </summary>
        internal static BuiltData ComputeData(IReadOnlyList<Donor> donors, MoonflowLook look, bool high, Site site, uint seed)
        {
            var result = new BuiltData();
            var water = new List<Donor>();
            var bank = new List<Donor>();
            foreach (var d in donors)
            {
                if (d == null || d.Vertices.Length == 0 || d.Triangles.Length < 3) continue;
                if (d.Role == Role.Water) water.Add(d);
                else if (d.Role == Role.Bank) bank.Add(d);
            }
            // only what the room itself repeats, near where it is seen: a one-off piece (a bush clump, a broken tree card,
            // a leaning reed bank) is scenery, and a copy of it on open water reads as debris (round 1, genk01)
            water = Families(water, site.FromWalk, MaxWaterFromWalk + MaxOffset, out int waterOneOffs);
            bank = Families(bank, site.FromWalk, MaxBankFromWalk + MaxOffset, out int bankOneOffs);
            result.WaterDonors = water.Count;
            result.BankDonors = bank.Count;
            result.OneOffs = waterOneOffs + bankOneOffs;
            var rates = Rates(look);
            float quality = high ? 1f : .5f;
            int cap = high ? HighMaxCopies : LowMaxCopies;
            int waterTarget = Mathf.Min(cap, Mathf.RoundToInt(water.Count * rates.Water * quality));
            int bankTarget = Mathf.Min(cap - waterTarget, Mathf.RoundToInt(bank.Count * rates.Bank * quality));
            var groups = new Dictionary<int, Group>();
            uint rng = seed == 0 ? 0x9E3779B9u : seed;
            int vertices = 0;

            var waterCells = new HashSet<long>();
            foreach (var d in water) waterCells.Add(Cell(d.Foot, WaterCell));
            var bankCells = new HashSet<long>();
            foreach (var d in bank) bankCells.Add(Cell(d.Foot, BankCell));

            if (water.Count > 0 && waterTarget > 0 && site.OnWater != null)
            {
                for (int attempt = 0; attempt < waterTarget * 8 && result.WaterCopies < waterTarget; attempt++)
                {
                    var donor = water[(int)(FloraRng.Next(ref rng) * water.Count) % water.Count];
                    var anchor = water[(int)(FloraRng.Next(ref rng) * water.Count) % water.Count];
                    var foot = Offset(anchor.Foot, ref rng);
                    foot.y = donor.Foot.y;
                    long cell = Cell(foot, WaterCell);
                    if (waterCells.Contains(cell)) continue;
                    float from = site.FromWalk != null ? site.FromWalk(foot) : float.MaxValue;
                    if (from < MinFromWalk || from > MaxWaterFromWalk) continue;
                    if (!site.OnWater(foot)) continue;
                    if (vertices + donor.Vertices.Length > MaxVertices) break;
                    waterCells.Add(cell);
                    vertices += Emit(groups, donor, foot, ref rng);
                    result.WaterCopies++;
                }
            }
            if (bank.Count > 0 && bankTarget > 0 && site.Ground != null)
            {
                for (int attempt = 0; attempt < bankTarget * 8 && result.BankCopies < bankTarget; attempt++)
                {
                    var donor = bank[(int)(FloraRng.Next(ref rng) * bank.Count) % bank.Count];
                    var anchor = bank[(int)(FloraRng.Next(ref rng) * bank.Count) % bank.Count];
                    var foot = Offset(anchor.Foot, ref rng);
                    long cell = Cell(foot, BankCell);
                    if (bankCells.Contains(cell)) continue;
                    if (site.Ground(foot) is not { } gy) continue;
                    foot.y = gy;
                    float from = site.FromWalk != null ? site.FromWalk(foot) : float.MaxValue;
                    if (from < MinFromWalk || from > MaxBankFromWalk) continue;
                    if (vertices + donor.Vertices.Length > MaxVertices) break;
                    bankCells.Add(cell);
                    vertices += Emit(groups, donor, foot, ref rng);
                    result.BankCopies++;
                }
            }
            foreach (var g in groups.Values)
            {
                result.Groups.Add(g);
                result.Triangles += g.Triangles.Count / 3;
            }
            result.Groups.Sort((a, b) => a.MaterialIndex.CompareTo(b.MaterialIndex));
            result.Log = string.Format(CultureInfo.InvariantCulture,
                "moonflow {0}: {1} water + {2} bank donor(s) ({7} one-off or far piece(s) left out) -> {3} water + {4} bank cop(ies), {5} draw(s), {6} triangle(s)",
                look.ToString().ToLowerInvariant(), result.WaterDonors, result.BankDonors, result.WaterCopies, result.BankCopies,
                result.Groups.Count, result.Triangles, result.OneOffs);
            return result;
        }

        /// <summary>A plant is copied only when the room has at least this many of its kind (same material, shape and size).</summary>
        internal const int MinFamily = 4;

        /// <summary>
        /// The donors worth copying: those within <paramref name="maxFromWalk"/> of the walk, and only families the room
        /// repeats (<see cref="MinFamily"/>+ islands of one material with the same triangle count and about the same height
        /// and spread). The game's lilies, blossoms and tufts come in dozens; a bush clump or a piece of a tree card once.
        /// </summary>
        internal static List<Donor> Families(List<Donor> donors, Func<Vector3, float>? fromWalk, float maxFromWalk, out int left)
        {
            var near = new List<Donor>(donors.Count);
            foreach (var d in donors)
                if (fromWalk == null || fromWalk(d.Foot) <= maxFromWalk) near.Add(d);
            var counts = new Dictionary<(int, int, int, int), int>();
            foreach (var d in near)
            {
                var key = FamilyKey(d);
                counts.TryGetValue(key, out int c);
                counts[key] = c + 1;
            }
            var kept = new List<Donor>(near.Count);
            foreach (var d in near)
                if (counts[FamilyKey(d)] >= MinFamily) kept.Add(d);
            left = donors.Count - kept.Count;
            return kept;
        }

        private static (int, int, int, int) FamilyKey(Donor d)
        {
            var min = d.Vertices[0];
            var max = min;
            foreach (var v in d.Vertices) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
            float height = max.y - min.y, spread = Mathf.Max(max.x - min.x, max.z - min.z);
            // log-sized bins: a copy of the same card turned or sized a little by the room's author still matches
            return (d.MaterialIndex, d.Triangles.Length / 3, Bin(height), Bin(spread));
        }

        private static int Bin(float size) => Mathf.RoundToInt(Mathf.Log(Mathf.Max(size, .5f), 1.5f));

        private static Vector3 Offset(Vector3 at, ref uint rng)
        {
            float angle = FloraRng.Next(ref rng) * Mathf.PI * 2f;
            // sqrt: an even spread over the ring's area, not bunched at its inner edge
            float r = Mathf.Lerp(MinOffset, MaxOffset, Mathf.Sqrt(FloraRng.Next(ref rng)));
            return new Vector3(at.x + Mathf.Cos(angle) * r, at.y, at.z + Mathf.Sin(angle) * r);
        }

        internal static long Cell(Vector3 p, float size) =>
            ((long)Mathf.FloorToInt(p.x / size) << 32) ^ (uint)Mathf.FloorToInt(p.z / size);

        /// <summary>One copy of a donor: turned about its foot, sized 0.85-1.15, its foot moved to <paramref name="foot"/>.</summary>
        private static int Emit(Dictionary<int, Group> groups, Donor d, Vector3 foot, ref uint rng)
        {
            if (!groups.TryGetValue(d.MaterialIndex, out var g))
                groups[d.MaterialIndex] = g = new Group { MaterialIndex = d.MaterialIndex };
            float yaw = FloraRng.Next(ref rng) * 360f;
            float scale = Mathf.Lerp(.85f, 1.15f, FloraRng.Next(ref rng));
            float seed = FloraRng.Next(ref rng);
            var turn = Quaternion.Euler(0f, yaw, 0f);
            int baseIndex = g.Vertices.Count;
            int n = d.Vertices.Length;
            for (int i = 0; i < n; i++)
            {
                var p = foot + turn * ((d.Vertices[i] - d.Foot) * scale);
                g.Vertices.Add(p);
                g.Normals.Add(d.Normals != null && i < d.Normals.Length ? turn * d.Normals[i] : Vector3.up);
                g.Uv0.Add(d.Uv0 != null && i < d.Uv0.Length ? d.Uv0[i] : Vector2.zero);
                g.Uv1.Add(d.Uv1 != null && i < d.Uv1.Length ? d.Uv1[i] : Vector2.zero);
                g.Colours.Add(d.Colours != null && i < d.Colours.Length ? d.Colours[i] : Color.white);
                var w = d.Weights != null && i < d.Weights.Length ? d.Weights[i] : Vector4.zero;
                // its own seed (copies never sway in step with their donor) and its sway sized with it
                g.Weights.Add(new Vector4(w.x, seed, w.z * scale, w.w));
                if (!g.HasBounds) { g.Bounds = new Bounds(p, Vector3.zero); g.HasBounds = true; }
                else g.Bounds.Encapsulate(p);
            }
            foreach (int t in d.Triangles) g.Triangles.Add(baseIndex + t);
            return n;
        }

        // ---- main thread --------------------------------------------------------------------------------------------

        private sealed class Draw
        {
            public Mesh Mesh = null!;
            public Material Material = null!;
            public Bounds Bounds;
        }

        private readonly List<Draw> _draws = new List<Draw>();
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly Plane[] _planes = new Plane[6];

        public int Copies { get; private set; }
        public int Triangles { get; private set; }
        public int DrawCount => _draws.Count;
        public int LastQueued { get; private set; }

        /// <summary>Main thread: one world-space mesh per donor material, drawn with the room's own foliage copy of it.</summary>
        internal void ApplyData(BuiltData? data, IReadOnlyList<Material?>? plantMaterials)
        {
            Clear();
            if (data == null || plantMaterials == null) return;
            foreach (var g in data.Groups)
            {
                int mi = g.MaterialIndex;
                if (mi < 0 || mi >= plantMaterials.Count || plantMaterials[mi] is not { } material || g.Triangles.Count < 3) continue;
                var mesh = new Mesh { name = "FloraMoonflow " + mi, hideFlags = HideFlags.HideAndDontSave };
                if (g.Vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(g.Vertices);
                mesh.SetNormals(g.Normals);
                mesh.SetUVs(0, g.Uv0);
                mesh.SetUVs(1, g.Uv1);
                mesh.SetColors(g.Colours);
                mesh.SetUVs(7, g.Weights);
                mesh.SetTriangles(g.Triangles, 0);
                // the sway moves a plant up to about a metre: its bounds grow by that
                var b = g.Bounds;
                b.Expand(20f);
                mesh.bounds = b;
                mesh.UploadMeshData(true);
                _draws.Add(new Draw { Mesh = mesh, Material = material, Bounds = b });
                Triangles += g.Triangles.Count / 3;
            }
            Copies = data.WaterCopies + data.BankCopies;
        }

        /// <summary>Queues the copies in the camera's view (one draw per material, world-space meshes).</summary>
        public void QueueDraws(FloraDrawPass pass, Camera camera)
        {
            LastQueued = 0;
            if (_draws.Count == 0) return;
            GeometryUtility.CalculateFrustumPlanes(camera, _planes);
            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                if (d.Material == null || !GeometryUtility.TestPlanesAABB(_planes, d.Bounds)) continue;
                pass.AddMesh(d.Mesh, d.Material, _block);
                LastQueued++;
            }
        }

        public void Clear()
        {
            foreach (var d in _draws) if (d.Mesh != null) CoreUtils.Destroy(d.Mesh);
            _draws.Clear();
            Copies = Triangles = LastQueued = 0;
        }

        public void Dispose() => Clear();
    }
}
