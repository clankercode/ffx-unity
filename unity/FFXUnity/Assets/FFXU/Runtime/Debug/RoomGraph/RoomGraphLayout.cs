// FFXU (lane B64, room-graph): deterministic world-map region and intra-region room layout.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>One laid-out region box on the world map.</summary>
    public sealed class RegionBox
    {
        public RoomRegionInfo Info { get; }
        public Rect Rect { get; internal set; }
        public IReadOnlyList<int> RoomMaps { get; }

        public RegionBox(RoomRegionInfo info, Rect rect, IReadOnlyList<int> roomMaps)
        {
            Info = info;
            Rect = rect;
            RoomMaps = roomMaps;
        }
    }

    /// <summary>Deterministic layout result: non-overlapping region boxes, room positions, and overall bounds.</summary>
    public sealed class RoomGraphLayoutResult
    {
        public IReadOnlyList<RegionBox> Regions { get; }
        public IReadOnlyDictionary<string, RegionBox> RegionsById { get; }
        public IReadOnlyDictionary<int, Vector2> Positions { get; }
        public Rect Bounds { get; }

        public RoomGraphLayoutResult(
            IReadOnlyList<RegionBox> regions,
            IReadOnlyDictionary<string, RegionBox> regionsById,
            IReadOnlyDictionary<int, Vector2> positions,
            Rect bounds)
        {
            Regions = regions;
            RegionsById = regionsById;
            Positions = positions;
            Bounds = bounds;
        }

        /// <summary>Returns the map number of the closest room within <paramref name="maxRadius"/> world units, or -1.</summary>
        public int FindRoomAt(Vector2 worldPos, float maxRadius)
        {
            float bestSq = maxRadius * maxRadius;
            int bestMap = -1;
            foreach (var kv in Positions)
            {
                Vector2 d = kv.Value - worldPos;
                float sq = d.x * d.x + d.y * d.y;
                if (sq <= bestSq)
                {
                    if (sq < bestSq || bestMap < 0 || kv.Key < bestMap)
                    {
                        bestSq = sq;
                        bestMap = kv.Key;
                    }
                }
            }
            return bestMap;
        }
    }

    /// <summary>
    /// Computes a deterministic world-map layout:
    /// 1. Region boxes are sized to their room counts, placed at Spira world-map anchors, and separated so none overlap.
    /// 2. Rooms inside each region are ordered by intra-region connectivity and relaxed with a deterministic force pass
    ///    (repulsion, spring attraction along intra-region edges, and gentle border pull toward cross-region neighbours),
    ///    followed by a minimum-separation pass so no two nodes overlap.
    /// </summary>
    public static class RoomGraphLayout
    {
        public const float HeaderHeight = 28f;
        private const float PadX = 26f;
        private const float PadTop = 44f;
        private const float PadBottom = 24f;
        private const float NodeSpacing = 54f;
        private const float MinBoxWidth = 176f;
        private const float MinBoxHeight = 112f;
        private const float BoxGap = 40f;
        private const float WorldMargin = 60f;
        private const int BoxResolveIterations = 80;
        private const int ForceIterations = 80;
        private const int SeparationIterations = 14;

        public static RoomGraphLayoutResult Compute(RoomGraphModel model)
        {
            var grouped = new Dictionary<string, List<RoomNode>>(StringComparer.Ordinal);
            foreach (var room in model.Rooms)
            {
                if (!grouped.TryGetValue(room.RegionId, out var list))
                {
                    list = new List<RoomNode>();
                    grouped[room.RegionId] = list;
                }
                list.Add(room);
            }

            var regionEntries = new List<(RoomRegionInfo Info, List<RoomNode> Rooms)>(grouped.Count);
            foreach (var kv in grouped)
            {
                kv.Value.Sort((a, b) => a.Map.CompareTo(b.Map));
                regionEntries.Add((RoomGraphRegions.ByRegionId(kv.Key), kv.Value));
            }
            regionEntries.Sort((a, b) =>
            {
                int c = a.Info.Order.CompareTo(b.Info.Order);
                return c != 0 ? c : string.Compare(a.Info.Id, b.Info.Id, StringComparison.Ordinal);
            });

            var boxes = new List<RegionBox>(regionEntries.Count);
            var boxesById = new Dictionary<string, RegionBox>(regionEntries.Count, StringComparer.Ordinal);
            for (int i = 0; i < regionEntries.Count; i++)
            {
                var (info, rooms) = regionEntries[i];
                var size = ComputeBoxSize(rooms.Count, info.Name);
                var rect = new Rect(info.Anchor.x - size.x * 0.5f, info.Anchor.y - size.y * 0.5f, size.x, size.y);
                var mapIds = new int[rooms.Count];
                for (int r = 0; r < rooms.Count; r++) mapIds[r] = rooms[r].Map;
                var box = new RegionBox(info, rect, mapIds);
                boxes.Add(box);
                boxesById[info.Id] = box;
            }

            ResolveRegionOverlaps(boxes);

            // Build undirected intra-region adjacency and cross-region target directions.
            var positions = new Dictionary<int, Vector2>(model.Rooms.Count);
            for (int bi = 0; bi < regionEntries.Count; bi++)
            {
                var (info, rooms) = regionEntries[bi];
                var box = boxes[bi];
                LayoutRegionRooms(model, info.Id, rooms, box.Rect, boxesById, positions);
            }

            Rect bounds = ComputeBounds(boxes);
            return new RoomGraphLayoutResult(boxes, boxesById, positions, bounds);
        }

        private static Vector2 ComputeBoxSize(int roomCount, string title)
        {
            int n = Math.Max(1, roomCount);
            int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n * 1.35)));
            int rows = Math.Max(1, (int)Math.Ceiling((double)n / cols));
            float titleMinW = Math.Max(MinBoxWidth, title.Length * 13.5f + 48f);
            float w = Math.Max(titleMinW, cols * NodeSpacing + PadX * 2f);
            float h = Math.Max(MinBoxHeight, rows * NodeSpacing + PadTop + PadBottom);
            return new Vector2(w, h);
        }

        private static void ResolveRegionOverlaps(List<RegionBox> boxes)
        {
            int n = boxes.Count;
            if (n <= 1) return;
            for (int iter = 0; iter < BoxResolveIterations; iter++)
            {
                bool moved = false;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        Rect a = boxes[i].Rect;
                        Rect b = boxes[j].Rect;
                        float dx = b.center.x - a.center.x;
                        float dy = b.center.y - a.center.y;
                        float minX = (a.width + b.width) * 0.5f + BoxGap;
                        float minY = (a.height + b.height) * 0.5f + BoxGap;
                        float ox = minX - Math.Abs(dx);
                        float oy = minY - Math.Abs(dy);
                        if (ox <= 0f || oy <= 0f) continue;

                        moved = true;
                        if (ox <= oy)
                        {
                            float sign = dx >= 0f ? 1f : -1f;
                            float shift = ox * 0.5f + 0.5f;
                            a.x -= sign * shift;
                            b.x += sign * shift;
                        }
                        else
                        {
                            float sign = dy >= 0f ? 1f : -1f;
                            float shift = oy * 0.5f + 0.5f;
                            a.y -= sign * shift;
                            b.y += sign * shift;
                        }
                        boxes[i].Rect = a;
                        boxes[j].Rect = b;
                    }
                }
                if (!moved) break;
            }
        }

        private static void LayoutRegionRooms(
            RoomGraphModel model,
            string regionId,
            List<RoomNode> rooms,
            Rect boxRect,
            Dictionary<string, RegionBox> boxesById,
            Dictionary<int, Vector2> positions)
        {
            int n = rooms.Count;
            if (n == 0) return;

            var inner = new Rect(
                boxRect.x + PadX,
                boxRect.y + PadTop,
                Math.Max(10f, boxRect.width - PadX * 2f),
                Math.Max(10f, boxRect.height - PadTop - PadBottom));

            if (n == 1)
            {
                positions[rooms[0].Map] = inner.center;
                return;
            }

            var localIndex = new Dictionary<int, int>(n);
            for (int i = 0; i < n; i++) localIndex[rooms[i].Map] = i;

            var adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>();

            var crossDir = new Vector2[n];
            var crossCount = new int[n];
            Vector2 selfCenter = boxRect.center;

            for (int i = 0; i < n; i++)
            {
                var room = rooms[i];
                AddNeighbors(room.Exits, i);
                AddNeighbors(room.Incoming, i);
            }

            void AddNeighbors(int[] neighborMaps, int i)
            {
                foreach (int nb in neighborMaps)
                {
                    if (localIndex.TryGetValue(nb, out int j))
                    {
                        if (j != i && !adj[i].Contains(j)) adj[i].Add(j);
                    }
                    else if (model.RoomsByMap.TryGetValue(nb, out var otherRoom)
                        && boxesById.TryGetValue(otherRoom.RegionId, out var otherBox))
                    {
                        Vector2 dir = otherBox.Rect.center - selfCenter;
                        float len = dir.magnitude;
                        if (len > 1e-3f)
                        {
                            crossDir[i] += dir / len;
                            crossCount[i]++;
                        }
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                adj[i].Sort();
                if (crossCount[i] > 0)
                {
                    float len = crossDir[i].magnitude;
                    crossDir[i] = len > 1e-3f ? crossDir[i] / len : Vector2.zero;
                }
            }

            // Deterministic BFS ordering so connected rooms begin adjacent on the initial grid.
            var order = BfsOrder(n, adj, crossCount);
            var pos = new Vector2[n];
            int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n * 1.35)));
            int rows = Math.Max(1, (int)Math.Ceiling((double)n / cols));
            float stepX = cols > 1 ? inner.width / (cols - 1) : 0f;
            float stepY = rows > 1 ? inner.height / (rows - 1) : 0f;

            for (int k = 0; k < n; k++)
            {
                int idx = order[k];
                int col = k % cols;
                int row = k / cols;
                float x = cols > 1 ? inner.x + col * stepX : inner.center.x;
                float y = rows > 1 ? inner.y + row * stepY : inner.center.y;
                // Tiny deterministic stagger breaks collinear symmetry in repulsion.
                float jitterX = (float)Math.Sin((idx + 1) * 1.7) * 3f;
                float jitterY = (float)Math.Cos((idx + 1) * 2.3) * 3f;
                pos[idx] = ClampToRect(new Vector2(x + jitterX, y + jitterY), inner);
            }

            // Deterministic Fruchterman-Reingold force relaxation with balanced interior distribution.
            float area = inner.width * inner.height;
            float ideal = Mathf.Clamp(Mathf.Sqrt(area / n) * 0.78f, 30f, 72f);
            float idealSq = ideal * ideal;
            float initialTemp = Math.Max(8f, Math.Min(inner.width, inner.height) * 0.20f);
            var disp = new Vector2[n];

            for (int iter = 0; iter < ForceIterations; iter++)
            {
                float t = 1f - (float)iter / ForceIterations;
                float temp = Math.Max(1.2f, initialTemp * t);
                Array.Clear(disp, 0, n);

                // Moderated repulsion between pairs so disconnected nodes spread across the box instead of pinning to walls.
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        Vector2 delta = pos[i] - pos[j];
                        float dist = delta.magnitude;
                        Vector2 dir;
                        if (dist < 0.01f)
                        {
                            float angle = (i * 37 + j * 17) * 0.1f;
                            dir = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
                            dist = 0.01f;
                        }
                        else
                        {
                            dir = delta / dist;
                        }
                        float force = (0.48f * idealSq) / dist;
                        Vector2 push = dir * force;
                        disp[i] += push;
                        disp[j] -= push;
                    }
                }

                // Spring attraction along intra-region edges.
                for (int i = 0; i < n; i++)
                {
                    var neighbors = adj[i];
                    for (int k = 0; k < neighbors.Count; k++)
                    {
                        int j = neighbors[k];
                        if (j <= i) continue;
                        Vector2 delta = pos[j] - pos[i];
                        float dist = delta.magnitude;
                        if (dist < 0.01f) continue;
                        float force = (dist * dist) / (ideal * 0.90f);
                        Vector2 pull = (delta / dist) * force;
                        disp[i] += pull;
                        disp[j] -= pull;
                    }
                }

                // Interior gravity (stronger for isolated nodes) and gentle border affinity for cross-region gateways.
                for (int i = 0; i < n; i++)
                {
                    Vector2 target = crossCount[i] > 0
                        ? new Vector2(
                            inner.center.x + crossDir[i].x * inner.width * 0.38f,
                            inner.center.y + crossDir[i].y * inner.height * 0.38f)
                        : inner.center;
                    float weight = crossCount[i] > 0 ? 0.24f : (adj[i].Count == 0 ? 0.26f : 0.12f);
                    disp[i] += (target - pos[i]) * weight;
                }

                for (int i = 0; i < n; i++)
                {
                    float len = disp[i].magnitude;
                    if (len > 1e-4f)
                    {
                        float step = Math.Min(len, temp);
                        pos[i] = ClampToRect(pos[i] + (disp[i] / len) * step, inner);
                    }
                }
            }

            // Final deterministic minimum-separation pass so nodes never overlap.
            float minDist = Math.Min(26f, ideal * 0.62f);
            for (int iter = 0; iter < SeparationIterations; iter++)
            {
                bool moved = false;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        Vector2 delta = pos[j] - pos[i];
                        float dist = delta.magnitude;
                        if (dist >= minDist) continue;
                        moved = true;
                        Vector2 dir;
                        if (dist < 0.01f)
                        {
                            float angle = (i * 29 + j * 13) * 0.17f;
                            dir = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
                            dist = 0.01f;
                        }
                        else
                        {
                            dir = delta / dist;
                        }
                        float push = (minDist - dist) * 0.5f + 0.1f;
                        pos[i] = ClampToRect(pos[i] - dir * push, inner);
                        pos[j] = ClampToRect(pos[j] + dir * push, inner);
                    }
                }
                if (!moved) break;
            }

            for (int i = 0; i < n; i++) positions[rooms[i].Map] = pos[i];
        }

        private static int[] BfsOrder(int n, List<int>[] adj, int[] crossCount)
        {
            var visited = new bool[n];
            var order = new int[n];
            int written = 0;
            var queue = new Queue<int>(n);

            // Pick unvisited seeds preferring gateway nodes, then highest degree, then lowest index.
            while (written < n)
            {
                int seed = -1;
                for (int i = 0; i < n; i++)
                {
                    if (visited[i]) continue;
                    if (seed < 0
                        || crossCount[i] > crossCount[seed]
                        || (crossCount[i] == crossCount[seed] && adj[i].Count > adj[seed].Count))
                    {
                        seed = i;
                    }
                }
                visited[seed] = true;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    order[written++] = u;
                    var neighbors = adj[u];
                    for (int k = 0; k < neighbors.Count; k++)
                    {
                        int v = neighbors[k];
                        if (!visited[v])
                        {
                            visited[v] = true;
                            queue.Enqueue(v);
                        }
                    }
                }
            }
            return order;
        }

        private static Vector2 ClampToRect(Vector2 p, Rect r) =>
            new Vector2(Mathf.Clamp(p.x, r.xMin, r.xMax), Mathf.Clamp(p.y, r.yMin, r.yMax));

        private static Rect ComputeBounds(List<RegionBox> boxes)
        {
            if (boxes.Count == 0) return new Rect(0f, 0f, 1000f, 700f);
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < boxes.Count; i++)
            {
                Rect r = boxes[i].Rect;
                if (r.xMin < minX) minX = r.xMin;
                if (r.yMin < minY) minY = r.yMin;
                if (r.xMax > maxX) maxX = r.xMax;
                if (r.yMax > maxY) maxY = r.yMax;
            }
            return new Rect(
                minX - WorldMargin,
                minY - WorldMargin,
                (maxX - minX) + WorldMargin * 2f,
                (maxY - minY) + WorldMargin * 2f);
        }
    }
}
