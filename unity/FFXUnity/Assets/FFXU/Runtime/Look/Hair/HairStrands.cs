// FFXU (lane B305, hanging-braids): world-space hanging chains for the rebuilt hair sheets (HairSurface, lane B245):
// Rikku's braids and feathers, Yuna's hair tie/tail and Kimahri's mane, Remastered only.
// The sheets were taken out of the game's cloth and moved only by B185's head-space offsets, so when a character
// lay down they kept their head-space shape and pointed up. Here each connected sheet group becomes one strand with a
// short chain of nodes (root pinned where the game pins the sheet); the chain hangs from the root in world space with
// gravity, damping, exact segment lengths and head/neck/shoulder/torso/floor collision, and the vertex shader moves
// each vertex with the rigid transform of the segment it lies on (strand id and arc fraction in UV4.zw).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.ModelDetail;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>The strands of one rebuilt part (one renderer): their rest nodes in mesh bind space and how to skin them.</summary>
    internal sealed class HairStrandSet
    {
        /// <summary>Nodes per strand, root first.</summary>
        internal const int Nodes = 6;
        internal const int Segments = Nodes - 1;
        /// <summary>Strands a part may have (the shader's array holds this many).</summary>
        internal const int MaxStrands = 8;
        /// <summary>Rows uploaded to the shader: three per segment (a 3x4 rigid transform). ClassicSurface.hlsl: FFXU_STRAND_ROWS.</summary>
        internal const int Rows = MaxStrands * Segments * 3;
        /// <summary>Bones kept per node (the two strongest of the nearest vertex).</summary>
        internal const int BonesPerNode = 2;

        internal readonly int Count;
        /// <summary>Count * Nodes rest node positions in mesh bind space.</summary>
        internal readonly Vector3[] NodeBind;
        /// <summary>Count * Nodes * BonesPerNode: bone index, weight, and the node in that bone's space (bindpose * node).</summary>
        internal readonly int[] NodeBone;
        internal readonly float[] NodeWeight;
        internal readonly Vector3[] NodeLocal;
        /// <summary>Arc length of each strand (bind units), root to the farthest vertex.</summary>
        internal readonly float[] Length;
        /// <summary>Vertices given to each strand (diagnostics).</summary>
        internal readonly int[] Vertices;
        /// <summary>Hanging strands past <see cref="MaxStrands"/> (the shortest), left to B185's offsets (diagnostics).</summary>
        internal int Dropped;
        /// <summary>Strands that joined a neighbour's chain (diagnostics).</summary>
        internal int Merged;

        internal HairStrandSet(int count)
        {
            Count = count;
            NodeBind = new Vector3[count * Nodes];
            NodeBone = new int[count * Nodes * BonesPerNode];
            NodeWeight = new float[count * Nodes * BonesPerNode];
            NodeLocal = new Vector3[count * Nodes * BonesPerNode];
            Length = new float[count];
            Vertices = new int[count];
        }

        internal string Describe()
        {
            var parts = new string[Count];
            for (int s = 0; s < Count; s++)
                parts[s] = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F2}/{1}", Length[s], Vertices[s]);
            return Count + " strands [" + string.Join(" ", parts) + "]" + (Merged > 0 ? " +" + Merged + " merged" : "")
                + (Dropped > 0 ? " (" + Dropped + " shorter left rigid)" : "");
        }

        /// <summary>Diagnostics: each strand's root and tip from the head centre, in head radii (bind space, -Y up).</summary>
        internal string Geometry(Vector3 headCenter, float headRadius)
        {
            var sb = new System.Text.StringBuilder();
            float r = Mathf.Max(headRadius, 1e-4f);
            for (int s = 0; s < Count; s++)
            {
                Vector3 a = (NodeBind[s * Nodes] - headCenter) / r, b = (NodeBind[s * Nodes + Nodes - 1] - headCenter) / r;
                sb.Append(System.FormattableString.Invariant($" s{s} root({a.x:F2},{a.y:F2},{a.z:F2}) tip({b.x:F2},{b.y:F2},{b.z:F2})"));
            }
            return sb.ToString();
        }
    }

    /// <summary>Finding the strands of a rebuilt part (worker thread, no Unity objects).</summary>
    internal static class HairStrands
    {
        /// <summary>A pin-free card within this share of the head radius of a strand hangs from it (feathers on a braid tip).</summary>
        internal const float BridgeReach = HairSurface.HungReach * 1.5f;
        /// <summary>Strands shorter than this share of the head radius stay rigid (B185's offsets only).</summary>
        internal const float MinLength = .2f;
        /// <summary>A strand's pins must gather within this share of its length of their centre (not a strap pinned at both ends).</summary>
        internal const float MaxRootSpread = .5f;
        /// <summary>Strands whose roots lie within this share of the head radius share one chain.</summary>
        internal const float MergeReach = .5f;
        /// <summary>A strand's tip must end at least this many head radii from the head centre (off the scalp).</summary>
        internal const float MinTipReach = 1.25f;
        /// <summary>The tip is the centre of the strand's last stretch: vertices this far along its length or more.</summary>
        internal const float TipBand = .8f;
        /// <summary>A strand's root may sit at most this many head radii above the head centre: knots and ties are
        /// at the back and sides; a lock rooted on the crown runs down the skull and folds into it when it hangs.</summary>
        internal const float MaxRootLift = .5f;

        /// <summary>A hair vertex whose four B185 weights (UV4.xy, UV5.xy) sum below this is held still: a pin.</summary>
        internal const float OwnHairPinWeight = 1e-4f;

        /// <summary>
        /// Lane B514: strands from a model's own hair slots (no cloth sheet, so no pin rows in the vertex colours). The
        /// vertices B185 holds still (all four weights zero: the scalp and the pinned roots) are the pins; the same
        /// filters as <see cref="Solve"/> keep only locks that hang off the head. Null when none hang. The FFX-2
        /// wedding Yuna (c121) has her nape and side locks in the hair mesh itself; the game's c043 has them on a sheet.
        /// </summary>
        internal static HairStrandSet? SolveOwnHair(LoopSubdivider.SubdividedMeshData data, IEnumerable<int> slots,
            float headRadius, Vector3 headCenter)
        {
            var uv4 = data.Uvs[4];
            var uv5 = data.Uvs[5];
            if (uv4 == null || uv5 == null || uv4.Length != data.Vertices.Length || uv5.Length != data.Vertices.Length) return null;
            return Solve(data, slots,
                (sub, i) => uv4[i].x + uv4[i].y + uv5[i].x + uv5[i].y < OwnHairPinWeight, headRadius, headCenter);
        }

        /// <summary>
        /// Groups the acquired sheets of <paramref name="data"/> into strands: vertices welded by position and joined
        /// by triangles; a group without pins joins the nearest group within <see cref="BridgeReach"/>; distance along
        /// the surface from the pins gives each vertex its arc fraction. Writes UV4.zw = (strand + 1, fraction) for
        /// strand vertices (UV4.xy, B185's weights, are kept) and returns the strands' rest nodes; null when none.
        /// With <paramref name="headCenter"/> (bind space, -Y up) only strands that hang off the head count: the tip
        /// ends below the head centre, further out than the root and at least <see cref="MinTipReach"/> radii out
        /// (the tip being the centre of the last <see cref="TipBand"/> of the strand), and the root is no more than
        /// <see cref="MaxRootLift"/> radii above the centre.
        /// Scalp and fringe locks that lie along the skull (c007, c107's top hair) stay on B185's offsets.
        /// </summary>
        internal static HairStrandSet? Solve(LoopSubdivider.SubdividedMeshData data, IEnumerable<int> acquired,
            Func<int, int, bool> isPin, float headRadius, Vector3? headCenter = null)
        {
            var uv4 = data.Uvs[4];
            if (uv4 == null || uv4.Length != data.Vertices.Length) return null;
            var verts = data.Vertices;
            // Welded nodes over the acquired slots' vertices.
            var nodeOf = new Dictionary<int, int>();
            var byKey = new Dictionary<Vector3Int, int>();
            var nodePos = new List<Vector3>();
            var nodePin = new List<bool>();
            var members = new List<List<int>>();
            int Node(int i)
            {
                if (nodeOf.TryGetValue(i, out int n)) return n;
                var key = Vector3Int.RoundToInt(verts[i] * 1000f);
                if (!byKey.TryGetValue(key, out n))
                {
                    n = nodePos.Count;
                    byKey.Add(key, n);
                    nodePos.Add(verts[i]); nodePin.Add(false); members.Add(new List<int>(2));
                }
                nodeOf.Add(i, n);
                members[n].Add(i);
                return n;
            }
            var edges = new List<(int A, int B, float W)>();
            foreach (int sub in acquired)
            {
                if ((uint)sub >= (uint)data.SubmeshIndices.Length) continue;
                var tris = data.SubmeshIndices[sub];
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = Node(tris[t]), b = Node(tris[t + 1]), c = Node(tris[t + 2]);
                    edges.Add((a, b, (nodePos[a] - nodePos[b]).magnitude));
                    edges.Add((b, c, (nodePos[b] - nodePos[c]).magnitude));
                    edges.Add((c, a, (nodePos[c] - nodePos[a]).magnitude));
                }
                foreach (int i in tris)
                    if (isPin(sub, i)) nodePin[Node(i)] = true;
            }
            int count = nodePos.Count;
            if (count == 0) return null;

            // Components.
            var parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            foreach (var e in edges) { int ra = Find(e.A), rb = Find(e.B); if (ra != rb) parent[ra] = rb; }
            var pinnedComp = new HashSet<int>();
            for (int i = 0; i < count; i++) if (nodePin[i]) pinnedComp.Add(Find(i));

            // Hung cards: a pin-free component joins the nearest reached component within reach, transitively.
            float reach = BridgeReach * headRadius;
            var reached = new HashSet<int>(pinnedComp);
            var compNodes = new Dictionary<int, List<int>>();
            for (int i = 0; i < count; i++)
            {
                int r = Find(i);
                if (!compNodes.TryGetValue(r, out var list)) compNodes.Add(r, list = new List<int>());
                list.Add(i);
            }
            // A grid of reach-sized cells finds each pin-free component's nearest reached node; components found in a
            // pass join together after it (so the result does not depend on dictionary order), passes repeat for chains.
            var grid = new Dictionary<Vector3Int, List<int>>();
            Vector3Int Cell(Vector3 p) => Vector3Int.FloorToInt(p / Mathf.Max(reach, 1e-6f));
            for (int i = 0; i < count; i++)
            {
                var key = Cell(nodePos[i]);
                if (!grid.TryGetValue(key, out var list)) grid.Add(key, list = new List<int>(4));
                list.Add(i);
            }
            var pending = new List<int>();
            foreach (var kv in compNodes) if (!reached.Contains(kv.Key)) pending.Add(kv.Key);
            pending.Sort();
            var joined = new List<int>();
            while (pending.Count > 0)
            {
                joined.Clear();
                foreach (int comp in pending)
                {
                    float best = reach; int bestA = -1, bestB = -1;
                    foreach (int a in compNodes[comp])
                    {
                        var c0 = Cell(nodePos[a]);
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                for (int dz = -1; dz <= 1; dz++)
                                {
                                    if (!grid.TryGetValue(new Vector3Int(c0.x + dx, c0.y + dy, c0.z + dz), out var near)) continue;
                                    foreach (int b in near)
                                    {
                                        if (!reached.Contains(Find(b))) continue;
                                        float d = (nodePos[a] - nodePos[b]).magnitude;
                                        if (d < best || d == best && bestA >= 0 && (a < bestA || a == bestA && b < bestB))
                                        { best = d; bestA = a; bestB = b; }
                                    }
                                }
                    }
                    if (bestA < 0) continue;
                    edges.Add((bestA, bestB, best));
                    joined.Add(comp);
                }
                if (joined.Count == 0) break;
                foreach (int comp in joined) { reached.Add(comp); pending.Remove(comp); }
            }

            // Distance along the surface from the pins.
            var adjacency = new List<(int To, float W)>[count];
            for (int i = 0; i < count; i++) adjacency[i] = new List<(int, float)>(6);
            foreach (var e in edges) { adjacency[e.A].Add((e.B, e.W)); adjacency[e.B].Add((e.A, e.W)); }
            var dist = new float[count];
            var root = new int[count];
            for (int i = 0; i < count; i++) { dist[i] = float.PositiveInfinity; root[i] = -1; }
            var heap = new SortedSet<(float D, int N)>();
            for (int i = 0; i < count; i++)
                if (nodePin[i]) { dist[i] = 0f; root[i] = Find(i); heap.Add((0f, i)); }
            while (heap.Count > 0)
            {
                var top = heap.Min; heap.Remove(top);
                if (top.D > dist[top.N]) continue;
                foreach (var (to, w) in adjacency[top.N])
                {
                    float nd = top.D + w;
                    if (nd < dist[to] - 1e-7f)
                    {
                        if (!float.IsPositiveInfinity(dist[to])) heap.Remove((dist[to], to));
                        dist[to] = nd;
                        root[to] = root[top.N];
                        heap.Add((nd, to));
                    }
                }
            }

            // Strands: the pinned component each node was reached from.
            var lengths = new Dictionary<int, float>();
            var sizes = new Dictionary<int, int>();
            var tipNode = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                if (root[i] < 0) continue;
                lengths.TryGetValue(root[i], out float l);
                if (!tipNode.ContainsKey(root[i]) || dist[i] > l) tipNode[root[i]] = i;
                lengths[root[i]] = Mathf.Max(l, dist[i]);
                sizes.TryGetValue(root[i], out int n); sizes[root[i]] = n + 1;
            }
            // A sheet pinned at both ends (a strap) is not a hanging strand: its pins' centre lies far from every pin.
            var pinSum = new Dictionary<int, Vector3>();
            var pinCount = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                if (!nodePin[i] || root[i] < 0) continue;
                pinSum.TryGetValue(root[i], out var ps); pinSum[root[i]] = ps + nodePos[i];
                pinCount.TryGetValue(root[i], out int pc); pinCount[root[i]] = pc + 1;
            }
            bool Hangs(int comp)
            {
                if (!pinCount.TryGetValue(comp, out int pc) || pc == 0) return false;
                Vector3 centre = pinSum[comp] / pc;
                float nearest = float.MaxValue;
                for (int i = 0; i < count; i++)
                    if (nodePin[i] && root[i] == comp) nearest = Mathf.Min(nearest, (nodePos[i] - centre).magnitude);
                return nearest <= MaxRootSpread * lengths[comp];
            }
            Vector3 RootOf(int comp) => pinSum[comp] / pinCount[comp];
            // The tip: the centre of the strand's last stretch (one far vertex can dip below a lock that lies on the skull).
            var tipSum = new Dictionary<int, Vector3>();
            var tipCount = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                if (root[i] < 0 || dist[i] < TipBand * lengths[root[i]]) continue;
                tipSum.TryGetValue(root[i], out var ts); tipSum[root[i]] = ts + nodePos[i];
                tipCount.TryGetValue(root[i], out int tc); tipCount[root[i]] = tc + 1;
            }
            // Off the head: a lock that ends on the scalp or above the head centre would fold into the skull when
            // it re-hangs; only strands whose tips hang away from and below the head are chains.
            bool OffHead(int comp)
            {
                if (headCenter is not { } c) return true;
                Vector3 tip = (tipCount.TryGetValue(comp, out int tc) ? tipSum[comp] / tc : nodePos[tipNode[comp]]) - c;
                Vector3 rootRel = RootOf(comp) - c;
                return tip.y > 0f && tip.magnitude > rootRel.magnitude && tip.magnitude >= MinTipReach * headRadius
                    && rootRel.y >= -MaxRootLift * headRadius;
            }
            var order = new List<int>();
            foreach (var kv in lengths)
                if (kv.Value >= MinLength * headRadius && Hangs(kv.Key) && OffHead(kv.Key)) order.Add(kv.Key);
            order.Sort((a, b) =>
            {
                int c = lengths[b].CompareTo(lengths[a]);
                // Ties by position, so the order does not depend on dictionary order.
                return c != 0 ? c : CompareVec(RootOf(a), RootOf(b));
            });
            // Neighbouring locks share one chain (they would swing together): a strand whose root lies within
            // MergeReach of a longer strand's root joins its chain; the longest groups get the shader's chains.
            float merge = MergeReach * headRadius;
            var heads = new List<int>();
            var id = new Dictionary<int, int>();
            int dropped = 0;
            foreach (int comp in order)
            {
                int best = -1; float bestD = merge;
                for (int h = 0; h < heads.Count; h++)
                {
                    float d = (RootOf(comp) - RootOf(heads[h])).magnitude;
                    if (d <= bestD) { bestD = d; best = h; }
                }
                if (best < 0 && heads.Count < HairStrandSet.MaxStrands) { best = heads.Count; heads.Add(comp); }
                if (best < 0) { dropped++; continue; }
                id[comp] = best;
            }
            if (heads.Count == 0) return null;

            var set = new HairStrandSet(heads.Count) { Dropped = dropped, Merged = id.Count - heads.Count };
            int K = HairStrandSet.Nodes;
            var sum = new Vector3[heads.Count * K];
            var weight = new float[heads.Count * K];
            for (int s = 0; s < heads.Count; s++) set.Length[s] = lengths[heads[s]];
            for (int i = 0; i < count; i++)
            {
                if (root[i] < 0 || !id.TryGetValue(root[i], out int s)) continue;
                float u = Mathf.Clamp01(dist[i] / set.Length[s]);
                set.Vertices[s]++;
                foreach (int v in members[i]) uv4[v] = new Vector4(uv4[v].x, uv4[v].y, s + 1, u);
                // Each node is the centre of the vertices around its arc position (pins alone for the root).
                for (int j = 0; j < K; j++)
                {
                    float w = j == 0 ? (dist[i] <= 1e-6f ? 1f : 0f) : Mathf.Max(0f, 1f - Mathf.Abs(u * (K - 1) - j));
                    if (w <= 0f) continue;
                    sum[s * K + j] += nodePos[i] * w;
                    weight[s * K + j] += w;
                }
            }
            for (int s = 0; s < heads.Count; s++)
            {
                for (int j = 0; j < K; j++)
                {
                    int n = s * K + j;
                    if (weight[n] > 1e-6f) set.NodeBind[n] = sum[n] / weight[n];
                    else if (j > 0) set.NodeBind[n] = set.NodeBind[n - 1];
                }
                // An empty band (a sparse strand) lies between its neighbours.
                for (int j = 1; j < K - 1; j++)
                {
                    int n = s * K + j;
                    if (weight[n] <= 1e-6f && weight[n + 1] > 1e-6f) set.NodeBind[n] = (set.NodeBind[n - 1] + set.NodeBind[n + 1]) * .5f;
                }
                for (int j = 0; j < K; j++) SkinNode(set, data, members, nodePos, root, id, s, j);
            }
            return set;
        }

        private static int CompareVec(Vector3 a, Vector3 b)
        {
            int c = a.x.CompareTo(b.x); if (c != 0) return c;
            c = a.y.CompareTo(b.y); if (c != 0) return c;
            return a.z.CompareTo(b.z);
        }

        /// <summary>A node is skinned as the strand's vertex nearest to it is (its two strongest bones).</summary>
        private static void SkinNode(HairStrandSet set, LoopSubdivider.SubdividedMeshData data, List<List<int>> members,
            List<Vector3> nodePos, int[] root, Dictionary<int, int> id, int s, int j)
        {
            int n = s * HairStrandSet.Nodes + j;
            Vector3 at = set.NodeBind[n];
            float best = float.MaxValue; int vertex = -1;
            for (int i = 0; i < nodePos.Count; i++)
            {
                if (root[i] < 0 || !id.TryGetValue(root[i], out int si) || si != s) continue;
                float d = (nodePos[i] - at).sqrMagnitude;
                if (d < best) { best = d; vertex = members[i][0]; }
            }
            var weights = data.BoneWeights;
            int o = n * HairStrandSet.BonesPerNode;
            if (vertex < 0 || weights == null || vertex >= weights.Length)
            {
                set.NodeBone[o] = 0; set.NodeWeight[o] = 1f;
                set.NodeLocal[o] = data.Bindposes.Length > 0 ? data.Bindposes[0].MultiplyPoint3x4(at) : at;
                return;
            }
            var bw = weights[vertex];
            (int B, float W) a = (bw.boneIndex0, bw.weight0), b = (bw.boneIndex1, bw.weight1);
            float total = a.W + b.W;
            if (total <= 1e-6f) { a.W = 1f; b.W = 0f; total = 1f; }
            set.NodeBone[o] = a.B; set.NodeWeight[o] = a.W / total;
            set.NodeBone[o + 1] = b.B; set.NodeWeight[o + 1] = b.W / total;
            set.NodeLocal[o] = (uint)a.B < (uint)data.Bindposes.Length ? data.Bindposes[a.B].MultiplyPoint3x4(at) : at;
            set.NodeLocal[o + 1] = (uint)b.B < (uint)data.Bindposes.Length ? data.Bindposes[b.B].MultiplyPoint3x4(at) : at;
        }
    }

    /// <summary>One draw's strands as simulated: world positions of every node (zero allocations per frame).</summary>
    internal sealed class HairStrandState
    {
        internal readonly int Count;
        /// <summary>Rest node positions this frame (skinned), filled by the caller before <see cref="HairStrandSolver.Step"/>.</summary>
        internal readonly Vector3[] Rest;
        internal readonly Vector3[] Pos, Vel, Target, PrevTarget, Old;
        /// <summary>
        /// Lane B534: last step's rest nodes, each node's rest velocity smoothed over one 30 Hz game update, and the
        /// clamped acceleration it feels this step (<see cref="HairStrandSolver.Step"/>). <see cref="Vel"/> is the
        /// velocity relative to the carrying body.
        /// </summary>
        internal readonly Vector3[] PrevRest, RestVel, Inertia;
        internal bool RestVelKnown;
        /// <summary>The shader's rows: three per segment, <see cref="HairStrandSet.Rows"/> in all.</summary>
        internal readonly Vector4[] Rows = new Vector4[HairStrandSet.Rows];
        internal bool Initialized;
        /// <summary>Diagnostics: the largest node offset from its rest position after the last step (world units).</summary>
        internal float LastMaxOffset;
        /// <summary>Diagnostics: true when the last step reset the strands to rest.</summary>
        internal bool LastSnapped;
        /// <summary>
        /// Lane B534 diagnostics: the largest distance a strand tip moved in the last step, in the world and measured from
        /// its own root (the swing alone, without the body carrying it); zero after a reset.
        /// </summary>
        internal float LastTipTravel, LastTipSwing, LastRestSwing;
        private readonly Vector3[] _tipWas, _swingWas, _restWas;
        private bool _tipsKnown;

        internal HairStrandState(int count)
        {
            Count = count;
            int n = count * HairStrandSet.Nodes;
            Rest = new Vector3[n]; Pos = new Vector3[n]; Vel = new Vector3[n];
            Target = new Vector3[n]; PrevTarget = new Vector3[n]; Old = new Vector3[n];
            PrevRest = new Vector3[n]; RestVel = new Vector3[n]; Inertia = new Vector3[n];
            _tipWas = new Vector3[count]; _swingWas = new Vector3[count]; _restWas = new Vector3[count];
        }

        /// <summary>Lane B534: measures how far each tip moved since the last step (<see cref="LastTipTravel"/>).</summary>
        internal void MeasureTips(bool reset)
        {
            int K = HairStrandSet.Nodes;
            float travel = 0f, swing = 0f, restSwing = 0f;
            for (int s = 0; s < Count; s++)
            {
                Vector3 tip = Pos[s * K + K - 1], rel = tip - Pos[s * K], restRel = Rest[s * K + K - 1] - Rest[s * K];
                if (_tipsKnown && !reset)
                {
                    travel = Mathf.Max(travel, (tip - _tipWas[s]).magnitude);
                    swing = Mathf.Max(swing, (rel - _swingWas[s]).magnitude);
                    restSwing = Mathf.Max(restSwing, (restRel - _restWas[s]).magnitude);
                }
                _tipWas[s] = tip;
                _swingWas[s] = rel;
                _restWas[s] = restRel;
            }
            _tipsKnown = true;
            LastTipTravel = travel;
            LastTipSwing = swing;
            LastRestSwing = restSwing;
        }
    }

    /// <summary>The hanging chain: drawn game time, substepped at 60 Hz or finer, stable at 30-240 fps and x1-x8.</summary>
    internal static class HairStrandSolver
    {
        internal const float MaxSubstep = 1f / 60f;
        internal const int MaxSubsteps = 16;
        /// <summary>
        /// Spring towards the gravity-relative rest shape ((rad/s)^2), root to tip, and the damping ratio. Lane B442:
        /// softer and less damped than B305's 70/26/.55 (the owner found Rikku's HD braids "very stiff"): a body move
        /// now swings the braid past its rest shape and back for about a second and a half, still the same at 30-240 fps.
        /// </summary>
        internal const float StiffRoot = 50f, StiffTip = 18f, Damping = .45f;
        /// <summary>How much each segment re-hangs under gravity when the head turns away from upright, root to tip.</summary>
        internal const float HangRoot = .5f, HangTip = 1f;
        /// <summary>A node further than this many strand lengths from its target means a teleport or a cut: reset.</summary>
        internal const float SnapLengths = 3f;
        /// <summary>
        /// Head tilt (degrees from upright) over which the strands go from the authored shape to hanging: an idle sway or
        /// a nod or a battle stance (the head leans 30-35 degrees, Yuna and Kimahri live) keeps the authored shape;
        /// lying down or hanging upside down hangs them fully.
        /// </summary>
        internal const float TiltStart = 40f, TiltFull = 80f;

        /// <summary>How far the strands re-hang for a head whose authored down is <paramref name="authoredDown"/> (0..1).</summary>
        internal static float HangAmount(Vector3 authoredDown)
        {
            float tilt = Vector3.Angle(authoredDown, Vector3.down);
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TiltStart, TiltFull, tilt));
        }

        /// <summary>
        /// The world direction the rest shape was authored hanging towards: the mesh bind space's down (+Y, since bind
        /// space has -Y up) carried by the head. Upright, it is world down and the rest shape is what hangs.
        /// </summary>
        internal static Vector3 AuthoredDown(in Matrix4x4 headBindToWorld)
        {
            Vector3 d = headBindToWorld.MultiplyVector(Vector3.up);
            return d.sqrMagnitude > 1e-12f ? d.normalized : Vector3.down;
        }

        /// <summary>
        /// Steps every strand of <paramref name="st"/> by <paramref name="dt"/> of drawn game time. The target shape is
        /// the rest shape turned, segment by segment, towards the rotation that takes <paramref name="authoredDown"/> to
        /// world down, by <see cref="HangAmount"/> (standing upright the target is the rest shape itself); nodes spring to it with damping, keep their
        /// rest segment lengths, and are kept out of the head, neck, shoulders, torso and below the floor.
        /// </summary>
        /// <remarks>
        /// Lane B534 (owner: "yuna while walking has crazy hair physics"): the strand rides with its skinned rest
        /// nodes, and only the swing relative to the body is simulated, against this frame's targets and colliders. The
        /// swing feels the body's acceleration as the chain solvers do (<see cref="PartyHairSolver"/>): smoothed over
        /// one 30 Hz game update and clamped to <see cref="PartyHairSolver.MaxInertiaAccel"/>. Integrated in the world,
        /// a walk start (about 5 g at the root) flung Yuna's 2.4-unit tie up to 4.6 units off its rest shape, and nodes
        /// lerped across substeps met colliders already at the frame's end.
        /// </remarks>
        internal static void Step(HairStrandState st, Vector3 authoredDown, in HairColliders colliders, float floorY,
            float dt, bool snap, float worldScale = 1f)
        {
            int K = HairStrandSet.Nodes;
            BuildTargets(st, authoredDown);
            float span = 0f;
            for (int s = 0; s < st.Count; s++) span = Mathf.Max(span, ChainLength(st.Rest, s * K));
            float snapSq = SnapLengths * SnapLengths * Mathf.Max(span * span, 1e-6f);
            bool reset = snap || !st.Initialized || !float.IsFinite(dt) || dt < 0f;
            if (!reset)
                for (int n = 0; n < st.Pos.Length; n++)
                    if (!IsFinite(st.Pos[n]) || (st.Pos[n] - st.Target[n]).sqrMagnitude > snapSq) { reset = true; break; }
            st.LastSnapped = reset;
            if (reset)
            {
                for (int n = 0; n < st.Pos.Length; n++)
                {
                    st.Pos[n] = st.Target[n];
                    st.Vel[n] = Vector3.zero;
                    st.PrevTarget[n] = st.Target[n];
                    st.PrevRest[n] = st.Rest[n];
                    st.RestVel[n] = Vector3.zero;
                }
                st.RestVelKnown = false;
                for (int s = 0; s < st.Count; s++) Constrain(st, s * K, colliders, floorY);
                st.Initialized = true;
                Measure(st);
                return;
            }

            if (dt <= 1e-6f)
            {
                // Paused (the game clock stands still, the skeleton may not: a battle close-up): each node keeps its
                // offset from its own target, so the strand moves and turns with the head (a root-only carry left
                // Yuna's beaded tie pointing the old way, inside her hair).
                for (int s = 0; s < st.Count; s++)
                {
                    int b = s * K;
                    for (int k = 0; k < K; k++) st.Pos[b + k] += st.Target[b + k] - st.PrevTarget[b + k];
                    st.Pos[b] = st.Rest[b];
                    KeepLengths(st, b);
                }
                // Review (B305): the next step starts from here, not from where the targets were before the pause.
                Array.Copy(st.Target, st.PrevTarget, st.Target.Length);
                // Lane B534: nor from where the body was (no carry or inertia kick on the first step after it).
                Array.Copy(st.Rest, st.PrevRest, st.Rest.Length);
                st.RestVelKnown = false;
                Measure(st);
                return;
            }

            // Lane B534: the body's move carries the whole strand (a steady walk or run is not a wind); what it feels of
            // that move is the rest nodes' acceleration, smoothed over one game update (drawn frames interpolate 30 Hz
            // updates) and clamped as the chain solvers clamp it, so a walk start or a stop swings the strand on with
            // weight without flinging it over the head.
            float scale = float.IsFinite(worldScale) && worldScale > 1e-4f ? worldScale : 1f;
            float maxSpeed = MaxRestSpeed * scale, maxAccel = PartyHairSolver.MaxInertiaAccel * scale;
            for (int n = 0; n < st.Pos.Length; n++)
            {
                Vector3 moved = st.Rest[n] - st.PrevRest[n];
                st.Pos[n] += moved;
                Vector3 raw = Vector3.ClampMagnitude(moved / dt, maxSpeed);
                Vector3 smooth = st.RestVelKnown ? PartyHairSolver.SmoothRestVelocity(st.RestVel[n], raw, dt) : raw;
                st.Inertia[n] = st.RestVelKnown ? -Vector3.ClampMagnitude((smooth - st.RestVel[n]) / dt, maxAccel) : Vector3.zero;
                st.RestVel[n] = smooth;
            }
            st.RestVelKnown = true;

            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / MaxSubstep), 1, MaxSubsteps);
            float h = dt / steps;
            for (int s = 0; s < st.Count; s++)
            {
                int b = s * K;
                st.Pos[b] = st.Target[b];
                st.Vel[b] = Vector3.zero;
                for (int i = 0; i < steps; i++)
                {
                    for (int k = 1; k < K; k++)
                    {
                        int n = b + k;
                        float t = k / (K - 1f);
                        float stiff = Mathf.Lerp(StiffRoot, StiffTip, t);
                        float damp = 2f * Damping * Mathf.Sqrt(stiff);
                        // The swing against the body: spring to this frame's target, damped relative to the body, pushed
                        // by the body's (clamped) acceleration.
                        st.Old[n] = st.Pos[n];
                        st.Vel[n] += ((st.Target[n] - st.Pos[n]) * stiff - st.Vel[n] * damp + st.Inertia[n]) * h;
                        st.Pos[n] += st.Vel[n] * h;
                    }
                    Constrain(st, b, colliders, floorY);
                    // Position-based: what the constraints moved becomes velocity.
                    for (int k = 1; k < K; k++) st.Vel[b + k] = (st.Pos[b + k] - st.Old[b + k]) / h;
                }
            }
            Array.Copy(st.Target, st.PrevTarget, st.Target.Length);
            Array.Copy(st.Rest, st.PrevRest, st.Rest.Length);
            Measure(st);
        }

        /// <summary>Lane B534: a rest node faster than this (units/s at world scale 1) is clamped before its acceleration is taken.</summary>
        internal const float MaxRestSpeed = 100f;

        private static void BuildTargets(HairStrandState st, Vector3 authoredDown)
        {
            int K = HairStrandSet.Nodes;
            Quaternion hang = Quaternion.FromToRotation(authoredDown, Vector3.down);
            float amount = HangAmount(authoredDown);
            for (int s = 0; s < st.Count; s++)
            {
                int b = s * K;
                st.Target[b] = st.Rest[b];
                for (int j = 0; j < K - 1; j++)
                {
                    Vector3 seg = st.Rest[b + j + 1] - st.Rest[b + j];
                    float len = seg.magnitude;
                    Vector3 d = len > 1e-7f ? seg / len : authoredDown;
                    // A share of the head-to-upright rotation (well defined upside down too, unlike a slerp of vectors).
                    float w = amount * Mathf.Lerp(HangRoot, HangTip, j / (K - 2f));
                    Vector3 dir = Quaternion.Slerp(Quaternion.identity, hang, w) * d;
                    st.Target[b + j + 1] = st.Target[b + j] + dir * len;
                }
            }
        }

        /// <summary>
        /// The ground the strands rest on: the actor's root height, but never above the bottom of the head sphere (a
        /// head is never inside the ground; a lying motion or a lifted root can put the root at the hips or higher).
        /// </summary>
        internal static float FloorFor(float rootY, in HairColliders colliders) =>
            colliders.HeadRadius > 1e-4f ? Mathf.Min(rootY, colliders.HeadCenter.y - colliders.HeadRadius) : rootY;

        private static float ChainLength(Vector3[] rest, int b)
        {
            float l = 0f;
            for (int k = 1; k < HairStrandSet.Nodes; k++) l += (rest[b + k] - rest[b + k - 1]).magnitude;
            return l;
        }

        /// <summary>
        /// Lengths and colliders, alternated; colliders last, so no node ends inside the head, the body or the floor
        /// (a segment may stretch by what the last push moved it).
        /// </summary>
        private static void Constrain(HairStrandState st, int b, in HairColliders colliders, float floorY)
        {
            KeepLengths(st, b);
            for (int pass = 0; pass < 2; pass++) { Collide(st, b, colliders, floorY); KeepLengths(st, b); }
            Collide(st, b, colliders, floorY);
        }

        /// <summary>Each segment keeps its rest length, walking out from the root.</summary>
        private static void KeepLengths(HairStrandState st, int b)
        {
            for (int k = 1; k < HairStrandSet.Nodes; k++)
            {
                float len = (st.Rest[b + k] - st.Rest[b + k - 1]).magnitude;
                Vector3 d = st.Pos[b + k] - st.Pos[b + k - 1];
                float m = d.magnitude;
                Vector3 dir = m > 1e-7f ? d / m : (st.Target[b + k] - st.Target[b + k - 1]).normalized;
                st.Pos[b + k] = st.Pos[b + k - 1] + dir * len;
            }
        }

        /// <summary>
        /// Head sphere, neck and shoulder capsules, a torso capsule down the spine and the floor. A collider is never
        /// larger than its distance to the node's own rest position: the authored shape is never pushed.
        /// </summary>
        private static void Collide(HairStrandState st, int b, in HairColliders c, float floorY)
        {
            for (int k = 1; k < HairStrandSet.Nodes; k++)
            {
                ref Vector3 p = ref st.Pos[b + k];
                Vector3 rest = st.Rest[b + k];
                if (c.HeadRadius > 1e-4f)
                    PartyHairSolver.ResolveSphere(ref p, c.HeadCenter, Fit(c.HeadRadius, (rest - c.HeadCenter).magnitude));
                if (c.HasShoulders && c.ShoulderRadius > 1e-4f)
                {
                    Capsule(ref p, rest, c.ChestCenter, c.HeadCenter, c.HeadRadius * .78f);
                    Capsule(ref p, rest, c.ChestCenter, c.LeftShoulder, c.ShoulderRadius);
                    Capsule(ref p, rest, c.ChestCenter, c.RightShoulder, c.ShoulderRadius);
                    Capsule(ref p, rest, c.ChestCenter, c.ChestCenter + (c.ChestCenter - c.HeadCenter) * 1.6f, c.ShoulderRadius * .8f);
                }
                if (float.IsFinite(floorY))
                {
                    float floor = Mathf.Min(floorY, rest.y);
                    if (p.y < floor) p.y = floor;
                }
            }
        }

        private static void Capsule(ref Vector3 p, Vector3 rest, Vector3 a, Vector3 b, float radius)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(rest - a, ab) / ab2) : 0f;
            float r = Fit(radius, (rest - (a + ab * t)).magnitude);
            PartyHairSolver.ResolveCapsule(ref p, a, b, r);
        }

        private static float Fit(float radius, float restDistance) => Mathf.Min(radius, restDistance * .98f);

        private static void Measure(HairStrandState st)
        {
            float max = 0f;
            for (int n = 0; n < st.Pos.Length; n++) max = Mathf.Max(max, (st.Pos[n] - st.Rest[n]).magnitude);
            st.LastMaxOffset = max;
            st.MeasureTips(st.LastSnapped);
        }

        /// <summary>
        /// The shader's rows: for each segment, the rigid transform taking its rest pose to where it hangs now (rotation
        /// between the rest and simulated segment directions, about the segment's start node). Unused rows stay zero.
        /// </summary>
        internal static void WriteRows(HairStrandState st)
        {
            int K = HairStrandSet.Nodes;
            for (int s = 0; s < st.Count && s < HairStrandSet.MaxStrands; s++)
                for (int j = 0; j < K - 1; j++)
                {
                    int n = s * K + j;
                    Vector3 restDir = st.Rest[n + 1] - st.Rest[n];
                    Vector3 simDir = st.Pos[n + 1] - st.Pos[n];
                    Quaternion q = restDir.sqrMagnitude > 1e-12f && simDir.sqrMagnitude > 1e-12f
                        ? Quaternion.FromToRotation(restDir, simDir) : Quaternion.identity;
                    var m = Matrix4x4.Rotate(q);
                    Vector3 t = st.Pos[n] - m.MultiplyVector(st.Rest[n]);
                    int r = (s * HairStrandSet.Segments + j) * 3;
                    st.Rows[r] = new Vector4(m.m00, m.m01, m.m02, t.x);
                    st.Rows[r + 1] = new Vector4(m.m10, m.m11, m.m12, t.y);
                    st.Rows[r + 2] = new Vector4(m.m20, m.m21, m.m22, t.z);
                }
        }

        /// <summary>
        /// The shader's blend for a vertex at arc fraction <paramref name="u"/> of strand <paramref name="s"/>: segment
        /// centres carry their own transform, between them two are blended, and the root eases in from no move (as
        /// ClassicSurface.hlsl does).
        /// </summary>
        internal static Vector3 Apply(Vector4[] rows, int s, float u, Vector3 p)
        {
            int S = HairStrandSet.Segments;
            float c = Mathf.Clamp01(u) * S - .5f;
            int k0 = Mathf.Clamp(Mathf.FloorToInt(c), 0, S - 1);
            int k1 = Mathf.Min(k0 + 1, S - 1);
            Vector3 a = Row(rows, (s * S + k0) * 3, p);
            // The root (u = 0) stays on the skin: from it to the first segment's centre, ease in from no move.
            if (c < 0f) return Vector3.Lerp(p, a, Mathf.Clamp01(1f + 2f * c));
            return Vector3.Lerp(a, Row(rows, (s * S + k1) * 3, p), Mathf.Clamp01(c - k0));
        }

        /// <summary>
        /// Review (B305): a direction (normal, tangent) at arc fraction <paramref name="u"/> turned as
        /// <see cref="Apply"/> moves the point (rotation part only, the same blend; ClassicSurface.hlsl FfxuStrandDir).
        /// </summary>
        internal static Vector3 ApplyDir(Vector4[] rows, int s, float u, Vector3 v)
        {
            int S = HairStrandSet.Segments;
            float c = Mathf.Clamp01(u) * S - .5f;
            int k0 = Mathf.Clamp(Mathf.FloorToInt(c), 0, S - 1);
            int k1 = Mathf.Min(k0 + 1, S - 1);
            Vector3 a = Dir(rows, (s * S + k0) * 3, v);
            if (c < 0f) return Vector3.Lerp(v, a, Mathf.Clamp01(1f + 2f * c));
            return Vector3.Lerp(a, Dir(rows, (s * S + k1) * 3, v), Mathf.Clamp01(c - k0));
        }

        private static Vector3 Dir(Vector4[] rows, int r, Vector3 v) =>
            new Vector3(rows[r].x * v.x + rows[r].y * v.y + rows[r].z * v.z,
                rows[r + 1].x * v.x + rows[r + 1].y * v.y + rows[r + 1].z * v.z,
                rows[r + 2].x * v.x + rows[r + 2].y * v.y + rows[r + 2].z * v.z);

        private static Vector3 Row(Vector4[] rows, int r, Vector3 p)
        {
            var p4 = new Vector4(p.x, p.y, p.z, 1f);
            return new Vector3(Vector4.Dot(rows[r], p4), Vector4.Dot(rows[r + 1], p4), Vector4.Dot(rows[r + 2], p4));
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
