#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>Per-character territorial summary computed by <see cref="SphereGridRegions"/>.</summary>
    internal struct RegionSummary
    {
        internal int CharacterId;
        internal Vector2 Centroid;
        internal float Radius;
        internal int NodeCount;
        internal bool Valid;
    }

    /// <summary>
    /// Cached territorial classification of all nodes, decorative clusters, and per-character label anchors on the
    /// Sphere Grid (both Standard and Expert layouts).
    /// </summary>
    internal sealed class SphereGridRegionMap
    {
        internal readonly int[] NodeOwner;
        internal readonly int[] ClusterOwner;
        internal readonly RegionSummary[] Summaries;
        internal readonly ulong GeometryVersion;
        internal readonly byte GridKind;

        internal SphereGridRegionMap(int[] nodeOwner, int[] clusterOwner, RegionSummary[] summaries,
            ulong geometryVersion, byte gridKind)
        {
            NodeOwner = nodeOwner;
            ClusterOwner = clusterOwner;
            Summaries = summaries;
            GeometryVersion = geometryVersion;
            GridKind = gridKind;
        }

        internal int OwnerOfNode(int node) =>
            (uint)node < (uint)NodeOwner.Length ? NodeOwner[node] : -1;

        internal int OwnerOfCluster(int cluster) =>
            (uint)cluster < (uint)ClusterOwner.Length ? ClusterOwner[cluster] : -1;
    }

    /// <summary>
    /// Pure Standard &amp; Expert Sphere Grid character-region classifier: seeds from canonical start nodes and
    /// per-character signature abilities, runs multi-source Dijkstra with heavy lock-boundary penalties, assigns
    /// cluster ownership by majority vote, and computes robust per-character centroids.
    /// </summary>
    internal static class SphereGridRegions
    {
        /// <summary>Edge weight across a normal link vs. any link touching a Level Lock.</summary>
        internal const int NormalEdgeCost = 1;
        internal const int LockEdgeCost = 100;

        /// <summary>Canonical Standard-grid start nodes for characters 0..6 (Tidus, Yuna, Auron, Kimahri, Wakka, Lulu, Rikku).</summary>
        internal static readonly int[] StandardStartNodes = new int[] { 0, 341, 540, 637, 56, 224, 448 };

        /// <summary>Canonical Expert-grid central hub start node seeded for Kimahri (character 3) at distance 1.</summary>
        internal const int ExpertCenterHubNode = 13;
        internal const int ExpertCenterHubCharacter = 3;

        /// <summary>
        /// Maps a signature ability's <see cref="BoardKind.Command"/> ID to its canonical character (0..6), or -1 if
        /// the command is not a character-defining signature ability.
        /// </summary>
        internal static int SignatureOwnerOfCommand(ushort command)
        {
            switch (command)
            {
                // 0 Tidus
                case 0x3006:
                case 0x3007:
                case 0x3015:
                case 0x3018:
                case 0x301a:
                case 0x3026:
                case 0x3036:
                case 0x3037:
                case 0x3038:
                case 0x3039:
                    return 0;

                // 1 Yuna
                case 0x3019:
                case 0x302b:
                case 0x302c:
                case 0x302d:
                case 0x302e:
                case 0x302f:
                case 0x3030:
                case 0x3031:
                case 0x3033:
                case 0x3034:
                case 0x3035:
                case 0x303a:
                case 0x303b:
                case 0x303c:
                case 0x303d:
                case 0x303e:
                case 0x303f:
                case 0x3040:
                    return 1;

                // 2 Auron
                case 0x300b:
                case 0x3010:
                case 0x3011:
                case 0x3012:
                case 0x3013:
                case 0x3022:
                case 0x3023:
                case 0x3025:
                case 0x3027:
                case 0x3059:
                    return 2;

                // 3 Kimahri
                case 0x301f:
                case 0x3020:
                case 0x3032:
                case 0x3053:
                    return 3;

                // 4 Wakka
                case 0x3008:
                case 0x3009:
                case 0x300a:
                case 0x300c:
                case 0x300d:
                case 0x300e:
                case 0x300f:
                case 0x301b:
                    return 4;

                // 5 Lulu
                case 0x301c:
                case 0x3029:
                case 0x3041:
                case 0x3042:
                case 0x3043:
                case 0x3044:
                case 0x3045:
                case 0x3046:
                case 0x3047:
                case 0x3048:
                case 0x3049:
                case 0x304a:
                case 0x304b:
                case 0x304c:
                case 0x304d:
                case 0x304e:
                case 0x304f:
                case 0x3052:
                    return 5;

                // 6 Rikku
                case 0x3014:
                case 0x3016:
                case 0x3017:
                case 0x301e:
                case 0x3024:
                case 0x3028:
                case 0x302a:
                case 0x3058:
                case 0x305e:
                case 0x305f:
                    return 6;

                default:
                    return -1;
            }
        }

        /// <summary>
        /// Returns <paramref name="cached"/> without allocating when the board's geometry version and grid kind are
        /// unchanged; otherwise recomputes and stores the new <see cref="SphereGridRegionMap"/>.
        /// </summary>
        internal static SphereGridRegionMap GetOrCompute(SphereGridBoard board, ref SphereGridRegionMap? cached)
        {
            board.RebuildAdjacencyIfNeeded();
            if (cached != null
                && cached.GeometryVersion == board.GeometryVersion
                && cached.GridKind == board.GridKind
                && cached.NodeOwner.Length == board.NodeCount
                && cached.ClusterOwner.Length == board.ClusterCount)
            {
                return cached;
            }
            cached = Compute(board);
            return cached;
        }

        /// <summary>Computes node ownership, cluster majority ownership, and per-character region summaries.</summary>
        internal static SphereGridRegionMap Compute(SphereGridBoard board)
        {
            board.RebuildAdjacencyIfNeeded();
            int n = board.NodeCount;
            int clusterCount = board.ClusterCount;

            int[] nodeOwner = new int[n];
            int[] dist = new int[n];
            bool[] isLock = new bool[n];

            for (int i = 0; i < n; i++)
            {
                nodeOwner[i] = -1;
                dist[i] = int.MaxValue;
                if (board.Nodes[i].Valid && board.TryGetKind(board.Nodes[i].Kind, out BoardKind kindInfo))
                    isLock[i] = kindInfo.IsLock;
            }

            var heap = new IntMinHeap(Math.Max(16, n));

            // Pass 1: seed every valid node holding a character's signature ability at distance 0.
            for (int i = 0; i < n; i++)
            {
                if (!board.Nodes[i].Valid) continue;
                if (!board.TryGetExactKind(board.Nodes[i].Kind, out BoardKind info)) continue;
                if (!info.IsAbility) continue;
                int sigChr = SignatureOwnerOfCommand(info.Command);
                if (sigChr < 0) continue;
                dist[i] = 0;
                nodeOwner[i] = sigChr;
                heap.Enqueue(i, 0);
            }

            // Pass 2: canonical start seeds by GridKind.
            if (board.GridKind == 0 || board.GridKind == 1)
            {
                for (int c = 0; c < StandardStartNodes.Length; c++)
                {
                    int startNode = StandardStartNodes[c];
                    if (startNode >= 0 && startNode < n && board.Nodes[startNode].Valid && dist[startNode] > 0)
                    {
                        dist[startNode] = 0;
                        nodeOwner[startNode] = c;
                        heap.Enqueue(startNode, 0);
                    }
                }
            }
            else if (board.GridKind == 2)
            {
                if (ExpertCenterHubNode < n && board.Nodes[ExpertCenterHubNode].Valid && dist[ExpertCenterHubNode] > 1)
                {
                    dist[ExpertCenterHubNode] = 1;
                    nodeOwner[ExpertCenterHubNode] = ExpertCenterHubCharacter;
                    heap.Enqueue(ExpertCenterHubNode, 1);
                }
            }

            // Multi-source Dijkstra: normal edges cost 1, lock-touching edges cost 100.
            while (heap.TryDequeue(out int u, out int du))
            {
                if (du != dist[u]) continue;
                int ou = nodeOwner[u];
                if (ou < 0) continue;

                int deg = board.NeighborLinkCount(u);
                for (int k = 0; k < deg; k++)
                {
                    int linkIdx = board.NeighborLinkAt(u, k);
                    int v = board.OtherEnd(linkIdx, u);
                    if (v < 0 || v >= n || v == u || !board.Nodes[v].Valid) continue;

                    int edgeCost = (isLock[u] || isLock[v]) ? LockEdgeCost : NormalEdgeCost;
                    int nd = du + edgeCost;
                    if (nd < dist[v] || (nd == dist[v] && (nodeOwner[v] < 0 || ou < nodeOwner[v])))
                    {
                        dist[v] = nd;
                        nodeOwner[v] = ou;
                        heap.Enqueue(v, nd);
                    }
                }
            }

            // Cluster majority vote.
            int[] clusterOwner = new int[clusterCount];
            for (int c = 0; c < clusterCount; c++) clusterOwner[c] = -1;

            if (clusterCount > 0)
            {
                int[] votes = new int[clusterCount * SphereGridBoard.MaxCharacters];
                for (int i = 0; i < n; i++)
                {
                    int owner = nodeOwner[i];
                    if (owner < 0) continue;
                    int cl = board.Nodes[i].Cluster;
                    if (cl >= 0 && cl < clusterCount)
                        votes[cl * SphereGridBoard.MaxCharacters + owner]++;
                }

                for (int cl = 0; cl < clusterCount; cl++)
                {
                    int baseIdx = cl * SphereGridBoard.MaxCharacters;
                    int bestChr = -1;
                    int bestVotes = 0;
                    for (int chr = 0; chr < SphereGridBoard.MaxCharacters; chr++)
                    {
                        int v = votes[baseIdx + chr];
                        if (v > bestVotes)
                        {
                            bestVotes = v;
                            bestChr = chr;
                        }
                    }
                    clusterOwner[cl] = bestChr;
                }
            }

            // Per-character region summaries (largest connected component + outlier-trimmed centroid & radius).
            RegionSummary[] summaries = ComputeSummaries(board, nodeOwner, isLock);
            return new SphereGridRegionMap(nodeOwner, clusterOwner, summaries, board.GeometryVersion, board.GridKind);
        }

        private static RegionSummary[] ComputeSummaries(SphereGridBoard board, int[] nodeOwner, bool[] isLock)
        {
            int n = board.NodeCount;
            var summaries = new RegionSummary[SphereGridBoard.MaxCharacters];
            var visited = new bool[n];
            var queue = new Queue<int>(64);
            var comp = new List<int>(128);
            var bestComp = new List<int>(128);
            var xs = new List<float>(128);
            var ys = new List<float>(128);
            var dists = new List<float>(128);

            for (int chr = 0; chr < SphereGridBoard.MaxCharacters; chr++)
            {
                int totalOwned = 0;
                for (int i = 0; i < n; i++)
                {
                    visited[i] = false;
                    if (nodeOwner[i] == chr) totalOwned++;
                }

                if (totalOwned == 0)
                {
                    summaries[chr] = new RegionSummary
                    {
                        CharacterId = chr,
                        Centroid = Vector2.zero,
                        Radius = 0f,
                        NodeCount = 0,
                        Valid = false,
                    };
                    continue;
                }

                bestComp.Clear();
                int bestMinNode = int.MaxValue;

                for (int start = 0; start < n; start++)
                {
                    if (nodeOwner[start] != chr || visited[start]) continue;

                    comp.Clear();
                    queue.Clear();
                    visited[start] = true;
                    queue.Enqueue(start);
                    int minNode = start;

                    while (queue.Count > 0)
                    {
                        int u = queue.Dequeue();
                        comp.Add(u);
                        if (u < minNode) minNode = u;

                        int deg = board.NeighborLinkCount(u);
                        for (int k = 0; k < deg; k++)
                        {
                            int linkIdx = board.NeighborLinkAt(u, k);
                            int v = board.OtherEnd(linkIdx, u);
                            if (v < 0 || v >= n || visited[v] || nodeOwner[v] != chr) continue;
                            // Keep lock boundaries from bridging stray pockets across territories.
                            if (isLock[u] || isLock[v]) continue;
                            visited[v] = true;
                            queue.Enqueue(v);
                        }
                    }

                    if (comp.Count > bestComp.Count || (comp.Count == bestComp.Count && minNode < bestMinNode))
                    {
                        bestComp.Clear();
                        bestComp.AddRange(comp);
                        bestMinNode = minNode;
                    }
                }

                // Robust centroid of bestComp: exclude extreme outliers (> 2x median distance from coordinate median).
                int coreCount = bestComp.Count;
                float sumX = 0f;
                float sumY = 0f;
                int kept = 0;

                if (coreCount >= 3)
                {
                    xs.Clear();
                    ys.Clear();
                    for (int i = 0; i < coreCount; i++)
                    {
                        BoardNode nd = board.Nodes[bestComp[i]];
                        xs.Add(nd.X);
                        ys.Add(nd.Y);
                    }
                    // lane B315: FloatSort gives the order of List<float>.Sort() without a comparer a call
                    FloatSort.Sort(xs);
                    FloatSort.Sort(ys);
                    float medX = xs[coreCount >> 1];
                    float medY = ys[coreCount >> 1];

                    dists.Clear();
                    for (int i = 0; i < coreCount; i++)
                    {
                        BoardNode nd = board.Nodes[bestComp[i]];
                        float dx = nd.X - medX;
                        float dy = nd.Y - medY;
                        dists.Add((float)Math.Sqrt(dx * dx + dy * dy));
                    }
                    FloatSort.Sort(dists);
                    float medDist = dists[coreCount >> 1];
                    float maxDist = medDist > 1e-3f ? 2f * medDist : float.MaxValue;

                    for (int i = 0; i < coreCount; i++)
                    {
                        BoardNode nd = board.Nodes[bestComp[i]];
                        float dx = nd.X - medX;
                        float dy = nd.Y - medY;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (d <= maxDist)
                        {
                            sumX += nd.X;
                            sumY += nd.Y;
                            kept++;
                        }
                    }
                }

                if (kept == 0)
                {
                    for (int i = 0; i < coreCount; i++)
                    {
                        BoardNode nd = board.Nodes[bestComp[i]];
                        sumX += nd.X;
                        sumY += nd.Y;
                    }
                    kept = coreCount;
                }

                Vector2 centroid = new Vector2(sumX / kept, sumY / kept);
                float radius = 0f;
                if (coreCount >= 3)
                {
                    // Bound radius over core nodes within the median outlier cutoff.
                    float medX = xs[coreCount >> 1];
                    float medY = ys[coreCount >> 1];
                    float medDist = dists[coreCount >> 1];
                    float maxDist = medDist > 1e-3f ? 2f * medDist : float.MaxValue;
                    for (int i = 0; i < coreCount; i++)
                    {
                        BoardNode nd = board.Nodes[bestComp[i]];
                        float mx = nd.X - medX;
                        float my = nd.Y - medY;
                        if (Math.Sqrt(mx * mx + my * my) > maxDist) continue;
                        float dx = nd.X - centroid.x;
                        float dy = nd.Y - centroid.y;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (d > radius) radius = d;
                    }
                }
                else
                {
                    for (int i = 0; i < coreCount; i++)
                    {
                        BoardNode nd = board.Nodes[bestComp[i]];
                        float dx = nd.X - centroid.x;
                        float dy = nd.Y - centroid.y;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (d > radius) radius = d;
                    }
                }

                summaries[chr] = new RegionSummary
                {
                    CharacterId = chr,
                    Centroid = centroid,
                    Radius = radius,
                    NodeCount = totalOwned,
                    Valid = true,
                };
            }

            return summaries;
        }
    }
}
