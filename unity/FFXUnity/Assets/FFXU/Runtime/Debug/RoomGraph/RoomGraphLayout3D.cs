// FFXU (lane B137, room-graph-3d): deterministic 3D Spira layout, regional elevation, and orbit camera math.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>Coarse zoom band of the 3D orbit camera (all of Spira → one region → one room &amp; neighbours).</summary>
    public enum RoomGraphZoomLevel : byte
    {
        Spira = 0,
        Region = 1,
        Room = 2,
    }

    /// <summary>One region's 3D plateau on the stylized Spira terrain.</summary>
    public sealed class RegionPlatform3D
    {
        public RoomRegionInfo Info { get; }
        public Vector3 Center { get; }
        public Vector2 SizeXZ { get; }
        public float BaseY { get; }
        public Bounds Bounds { get; }
        public IReadOnlyList<int> RoomMaps { get; }

        public RegionPlatform3D(
            RoomRegionInfo info,
            Vector3 center,
            Vector2 sizeXZ,
            float baseY,
            Bounds bounds,
            IReadOnlyList<int> roomMaps)
        {
            Info = info;
            Center = center;
            SizeXZ = sizeXZ;
            BaseY = baseY;
            Bounds = bounds;
            RoomMaps = roomMaps;
        }
    }

    /// <summary>Deterministic 3D layout for all Spira regions and field rooms.</summary>
    public sealed class RoomGraphLayout3DResult
    {
        public IReadOnlyList<RegionPlatform3D> Regions { get; }
        public IReadOnlyDictionary<string, RegionPlatform3D> RegionsById { get; }
        public IReadOnlyDictionary<int, Vector3> Positions { get; }
        public Bounds WorldBounds { get; }
        public Vector2 Origin2D { get; }

        public RoomGraphLayout3DResult(
            IReadOnlyList<RegionPlatform3D> regions,
            IReadOnlyDictionary<string, RegionPlatform3D> regionsById,
            IReadOnlyDictionary<int, Vector3> positions,
            Bounds worldBounds,
            Vector2 origin2D)
        {
            Regions = regions;
            RegionsById = regionsById;
            Positions = positions;
            WorldBounds = worldBounds;
            Origin2D = origin2D;
        }

        /// <summary>Maps a 2D layout coordinate (X East, Y South) to 3D Spira world space (X East, Z North).</summary>
        public Vector3 ToWorldXZ(Vector2 p2d, float y) =>
            new Vector3(
                (p2d.x - Origin2D.x) * RoomGraphLayout3D.WorldScale,
                y,
                -(p2d.y - Origin2D.y) * RoomGraphLayout3D.WorldScale);
    }

    /// <summary>
    /// Computes a deterministic 3D Spira diorama layout seeded by <see cref="RoomGraphLayout"/>:
    /// <list type="bullet">
    /// <item>Preserves Spira world-map geography (+X East, +Z North; Besaid southwest of Kilika, Luca north of Kilika,
    /// Gagazet north of Calm Lands, Zanarkand north of Gagazet).</item>
    /// <item>Assigns stylized geographic elevation per region (ocean at Y=0, islands low, highroads mid, Mt. Gagazet
    /// high, Airship &amp; Sin floating above).</item>
    /// <item>Runs a deterministic 3D force + elevation layering + minimum-separation pass so no two room nodes sit on
    /// top of each other.</item>
    /// </list>
    /// </summary>
    public static class RoomGraphLayout3D
    {
        /// <summary>World-map units (2D) to 3D diorama meters: ~3300×2100 becomes ~132×84 units.</summary>
        public const float WorldScale = 0.04f;
        /// <summary>Guaranteed minimum 3D center-to-center distance between any two room nodes.</summary>
        public const float MinNodeSeparation = 1.05f;
        private const float NodeBaseClearance = 1.35f;
        private const float MaxLayerLift = 2.60f;
        private const int Force3DIterations = 28;
        private const int Separation3DIterations = 16;

        /// <summary>Stylized Spira terrain elevation (in 3D diorama units above the ocean plane Y=0) per region.</summary>
        public static float RegionElevation(string regionId)
        {
            return regionId switch
            {
                "ss-liki"         => 0.35f,
                "ss-winno"        => 0.35f,
                "baaj"            => 0.65f,
                "besaid"          => 0.85f,
                "kilika"          => 0.85f,
                "bikanel"         => 0.90f,
                "luca"            => 1.05f,
                "omega"           => 1.15f,
                "moonflow"        => 1.15f,
                "zanarkand-dream" => 1.25f,
                "miihen"          => 1.35f,
                "djose"           => 1.65f,
                "thunder-plains"  => 1.75f,
                "guadosalam"      => 1.90f,
                "mushroom-rock"   => 2.05f,
                "macalania"       => 2.35f,
                "calm-lands"      => 2.45f,
                "bevelle"         => 2.75f,
                "zanarkand"       => 3.15f,
                "gagazet"         => 4.25f,
                "sin"             => 5.35f,
                "airship"         => 6.40f,
                _                 => 0.70f,
            };
        }

        /// <summary>True for regions that float over the ocean/sky rather than resting on a landmass.</summary>
        public static bool IsFloatingRegion(string regionId) =>
            regionId == "airship" || regionId == "sin" || regionId == "ss-liki" || regionId == "ss-winno";

        public static RoomGraphLayout3DResult Compute(RoomGraphModel model, RoomGraphLayoutResult layout2D)
        {
            Vector2 origin2D = layout2D.Bounds.center;
            var platforms = new List<RegionPlatform3D>(layout2D.Regions.Count);
            var platformsById = new Dictionary<string, RegionPlatform3D>(layout2D.Regions.Count, StringComparer.Ordinal);
            var positions = new Dictionary<int, Vector3>(model.Rooms.Count);

            for (int r = 0; r < layout2D.Regions.Count; r++)
            {
                var box = layout2D.Regions[r];
                float baseY = RegionElevation(box.Info.Id);
                Vector3 center = new Vector3(
                    (box.Rect.center.x - origin2D.x) * WorldScale,
                    baseY,
                    -(box.Rect.center.y - origin2D.y) * WorldScale);
                Vector2 sizeXZ = new Vector2(
                    Mathf.Max(box.Rect.width * WorldScale, 3.6f),
                    Mathf.Max(box.Rect.height * WorldScale, 2.8f));

                LayoutRegionRooms3D(model, layout2D, box, origin2D, baseY, center, sizeXZ, positions);

                var regionBounds = new Bounds(center, new Vector3(sizeXZ.x, 1.0f, sizeXZ.y));
                for (int i = 0; i < box.RoomMaps.Count; i++)
                {
                    if (positions.TryGetValue(box.RoomMaps[i], out Vector3 rp))
                        regionBounds.Encapsulate(rp + new Vector3(0.6f, 0.6f, 0.6f));
                }

                var platform = new RegionPlatform3D(box.Info, center, sizeXZ, baseY, regionBounds, box.RoomMaps);
                platforms.Add(platform);
                platformsById[box.Info.Id] = platform;
            }

            // Compute tight world bounds covering all regions and nodes.
            Bounds worldBounds;
            if (platforms.Count > 0)
            {
                worldBounds = platforms[0].Bounds;
                for (int i = 1; i < platforms.Count; i++)
                    worldBounds.Encapsulate(platforms[i].Bounds);
            }
            else
            {
                worldBounds = new Bounds(Vector3.zero, new Vector3(80f, 10f, 60f));
            }
            worldBounds.Encapsulate(new Vector3(worldBounds.min.x, 0f, worldBounds.min.z));

            return new RoomGraphLayout3DResult(platforms, platformsById, positions, worldBounds, origin2D);
        }

        private static void LayoutRegionRooms3D(
            RoomGraphModel model,
            RoomGraphLayoutResult layout2D,
            RegionBox box,
            Vector2 origin2D,
            float baseY,
            Vector3 regionCenter,
            Vector2 sizeXZ,
            Dictionary<int, Vector3> positions)
        {
            int n = box.RoomMaps.Count;
            if (n == 0) return;

            var localIdx = new Dictionary<int, int>(n);
            for (int i = 0; i < n; i++) localIdx[box.RoomMaps[i]] = i;

            var adj = new List<int>[n];
            var isGateway = new bool[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>();

            for (int i = 0; i < n; i++)
            {
                int map = box.RoomMaps[i];
                if (!model.RoomsByMap.TryGetValue(map, out var room)) continue;
                AccumulateLinks(room.Exits, i);
                AccumulateLinks(room.Incoming, i);
            }

            void AccumulateLinks(int[] links, int i)
            {
                for (int k = 0; k < links.Length; k++)
                {
                    int nb = links[k];
                    if (localIdx.TryGetValue(nb, out int j))
                    {
                        if (j != i && !adj[i].Contains(j)) adj[i].Add(j);
                    }
                    else if (model.RoomsByMap.ContainsKey(nb))
                    {
                        isGateway[i] = true;
                    }
                }
            }

            // Deterministic BFS depth inside the region gives a clean vertical cascade over the plateau.
            var depth = ComputeBfsDepth(n, adj, isGateway);
            int maxDepth = 1;
            for (int i = 0; i < n; i++) if (depth[i] > maxDepth) maxDepth = depth[i];

            float halfX = Mathf.Max(0.8f, sizeXZ.x * 0.5f - 0.65f);
            float halfZ = Mathf.Max(0.8f, sizeXZ.y * 0.5f - 0.65f);
            float minY = baseY + NodeBaseClearance;
            float maxY = minY + MaxLayerLift;

            var pos = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                int map = box.RoomMaps[i];
                Vector2 p2 = layout2D.Positions.TryGetValue(map, out var v2) ? v2 : box.Rect.center;
                float x = (p2.x - origin2D.x) * WorldScale;
                float z = -(p2.y - origin2D.y) * WorldScale;
                float depthFrac = maxDepth > 0 ? (float)depth[i] / maxDepth : 0f;
                // Subtle deterministic vertical variation so stacked links read cleanly in 3D orbit.
                float wave = Mathf.Sin((map * 1.37f + i * 0.83f)) * 0.22f;
                float y = Mathf.Clamp(minY + depthFrac * (MaxLayerLift * 0.72f) + wave + 0.25f, minY, maxY);
                pos[i] = ClampToRegion(new Vector3(x, y, z), regionCenter, halfX, halfZ, minY, maxY);
            }

            if (n > 1)
            {
                // Light 3D spring relaxation along intra-region edges + 3D repulsion.
                var disp = new Vector3[n];
                float ideal = Mathf.Clamp(Mathf.Sqrt((sizeXZ.x * sizeXZ.y) / n) * 0.72f, 1.35f, 3.2f);
                for (int iter = 0; iter < Force3DIterations; iter++)
                {
                    float temp = Mathf.Lerp(0.45f, 0.06f, (float)iter / Force3DIterations);
                    Array.Clear(disp, 0, n);

                    for (int i = 0; i < n; i++)
                    {
                        for (int j = i + 1; j < n; j++)
                        {
                            Vector3 d = pos[i] - pos[j];
                            float dist = d.magnitude;
                            if (dist > ideal * 2.4f) continue;
                            Vector3 dir = dist > 1e-4f
                                ? d / dist
                                : DeterministicUnitDir(i, j);
                            float push = (0.28f * ideal * ideal) / Mathf.Max(dist, 0.15f);
                            Vector3 f = new Vector3(dir.x * push, dir.y * push * 0.45f, dir.z * push);
                            disp[i] += f;
                            disp[j] -= f;
                        }
                    }

                    for (int i = 0; i < n; i++)
                    {
                        var nbs = adj[i];
                        for (int k = 0; k < nbs.Count; k++)
                        {
                            int j = nbs[k];
                            if (j <= i) continue;
                            Vector3 d = pos[j] - pos[i];
                            float dist = d.magnitude;
                            if (dist < 1e-4f) continue;
                            float pull = (dist - ideal * 0.9f) * 0.22f;
                            Vector3 f = (d / dist) * pull;
                            disp[i] += f;
                            disp[j] -= f;
                        }
                    }

                    for (int i = 0; i < n; i++)
                    {
                        float len = disp[i].magnitude;
                        if (len > 1e-4f)
                        {
                            float step = Mathf.Min(len, temp);
                            pos[i] = ClampToRegion(pos[i] + (disp[i] / len) * step, regionCenter, halfX, halfZ, minY, maxY);
                        }
                    }
                }

                // Final deterministic 3D minimum-separation pass so no two nodes ever overlap.
                for (int iter = 0; iter < Separation3DIterations; iter++)
                {
                    bool moved = false;
                    for (int i = 0; i < n; i++)
                    {
                        for (int j = i + 1; j < n; j++)
                        {
                            Vector3 d = pos[j] - pos[i];
                            float dist = d.magnitude;
                            if (dist >= MinNodeSeparation) continue;
                            moved = true;
                            Vector3 dir = dist > 1e-4f ? d / dist : DeterministicUnitDir(i, j);
                            float push = (MinNodeSeparation - dist) * 0.5f + 0.02f;
                            pos[i] = ClampToRegion(pos[i] - dir * push, regionCenter, halfX, halfZ, minY, maxY);
                            pos[j] = ClampToRegion(pos[j] + dir * push, regionCenter, halfX, halfZ, minY, maxY);
                        }
                    }
                    if (!moved) break;
                }
            }

            for (int i = 0; i < n; i++)
                positions[box.RoomMaps[i]] = pos[i];
        }

        private static int[] ComputeBfsDepth(int n, List<int>[] adj, bool[] isGateway)
        {
            var depth = new int[n];
            for (int i = 0; i < n; i++) depth[i] = -1;
            var queue = new Queue<int>(n);

            for (int start = 0; start < n; start++)
            {
                if (depth[start] >= 0) continue;
                int seed = -1;
                for (int i = 0; i < n; i++)
                {
                    if (depth[i] >= 0) continue;
                    if (seed < 0 || (isGateway[i] && !isGateway[seed])
                        || (isGateway[i] == isGateway[seed] && adj[i].Count > adj[seed].Count))
                        seed = i;
                }
                if (seed < 0) break;
                depth[seed] = 0;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    var nbs = adj[u];
                    for (int k = 0; k < nbs.Count; k++)
                    {
                        int v = nbs[k];
                        if (depth[v] < 0)
                        {
                            depth[v] = depth[u] + 1;
                            queue.Enqueue(v);
                        }
                    }
                }
            }
            for (int i = 0; i < n; i++) if (depth[i] < 0) depth[i] = 0;
            return depth;
        }

        private static Vector3 DeterministicUnitDir(int i, int j)
        {
            float a = (i * 37 + j * 17) * 0.19f;
            float b = (i * 13 + j * 29) * 0.11f;
            return new Vector3(Mathf.Cos(a), Mathf.Sin(b) * 0.35f, Mathf.Sin(a)).normalized;
        }

        private static Vector3 ClampToRegion(Vector3 p, Vector3 center, float halfX, float halfZ, float minY, float maxY) =>
            new Vector3(
                Mathf.Clamp(p.x, center.x - halfX, center.x + halfX),
                Mathf.Clamp(p.y, minY, maxY),
                Mathf.Clamp(p.z, center.z - halfZ, center.z + halfZ));
    }

    /// <summary>
    /// Pure orbit camera model for the 3D room graph: smooth damping across Spira / Region / Room zoom levels,
    /// mouse orbit/pan/wheel, keyboard/pad controls, and exact projection math usable in both runtime and EditMode tests.
    /// </summary>
    public sealed class RoomGraphOrbitCamera
    {
        public const float MinDistance = 5.5f;
        public const float MaxDistance = 175f;
        public const float MinPitchDeg = 16f;
        public const float MaxPitchDeg = 82f;
        public const float FovDeg = 42f;
        public const float RegionZoomThreshold = 68f;
        public const float RoomZoomThreshold = 22f;
        public const float DefaultRoomDistance = 15.5f;
        public const float DefaultYawDeg = 0f;
        public const float DefaultPitchDeg = 48f;
        private const float DampLambda = 11f;

        public Vector3 Target { get; private set; }
        public float YawDeg { get; private set; } = DefaultYawDeg;
        public float PitchDeg { get; private set; } = DefaultPitchDeg;
        public float Distance { get; private set; } = 120f;

        public Vector3 DesiredTarget { get; private set; }
        public float DesiredYawDeg { get; private set; } = DefaultYawDeg;
        public float DesiredPitchDeg { get; private set; } = DefaultPitchDeg;
        public float DesiredDistance { get; private set; } = 120f;

        public RoomGraphZoomLevel ZoomLevel => ClassifyZoom(Distance);

        public static RoomGraphZoomLevel ClassifyZoom(float distance)
        {
            if (distance >= RegionZoomThreshold) return RoomGraphZoomLevel.Spira;
            if (distance >= RoomZoomThreshold) return RoomGraphZoomLevel.Region;
            return RoomGraphZoomLevel.Room;
        }

        public Vector3 Position => Target + OffsetVector(YawDeg, PitchDeg, Distance);

        public Quaternion Rotation => Quaternion.LookRotation((Target - Position).normalized, Vector3.up);

        private Vector3 DesiredPosition => DesiredTarget + OffsetVector(DesiredYawDeg, DesiredPitchDeg, DesiredDistance);

        private Quaternion DesiredRotation => Quaternion.LookRotation((DesiredTarget - DesiredPosition).normalized, Vector3.up);

        /// <summary>Returns the camera offset from <see cref="Target"/> for the given yaw/pitch/distance.</summary>
        public static Vector3 OffsetVector(float yawDeg, float pitchDeg, float distance)
        {
            float yawRad = yawDeg * Mathf.Deg2Rad;
            float pitchRad = pitchDeg * Mathf.Deg2Rad;
            float cosP = Mathf.Cos(pitchRad);
            // Yaw = 0 places camera on the south (-Z) side looking north (+Z), with east to the right (+X).
            // Positive yaw moves the camera right (+right) around Target; positive pitch lifts the camera
            // higher so it looks more downward (16°..82°).
            // Map-viewer "grab the world" orbit convention (B147):
            //   - drag / push right => negative deltaYaw (camera orbits left; world turns right under pointer)
            //   - drag / push up    => positive deltaPitch (camera looks more downward; tilts far side away)
            return new Vector3(
                Mathf.Sin(yawRad) * cosP * distance,
                Mathf.Sin(pitchRad) * distance,
                -Mathf.Cos(yawRad) * cosP * distance);
        }

        /// <summary>Horizontal ground-plane right and forward vectors aligned to the current camera yaw.</summary>
        public void GetGroundAxes(out Vector3 right, out Vector3 forward)
        {
            float yawRad = YawDeg * Mathf.Deg2Rad;
            right = new Vector3(Mathf.Cos(yawRad), 0f, Mathf.Sin(yawRad));
            forward = new Vector3(-Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
        }

        public void FitWorld(Bounds worldBounds, float aspect, bool immediate = false)
        {
            float safeAspect = Mathf.Clamp(aspect, 0.5f, 3.5f);
            float halfFovRad = FovDeg * 0.5f * Mathf.Deg2Rad;
            float tanV = Mathf.Tan(halfFovRad);
            float tanH = tanV * safeAspect;

            float radiusX = Mathf.Max(worldBounds.extents.x, 12f);
            float radiusZ = Mathf.Max(worldBounds.extents.z, 10f);
            // Project footprint onto tilted camera plane at pitch 52° with bottom margin clear of the hint bar.
            float pitch = 52f;
            float distH = (radiusX * 1.18f) / tanH;
            float distV = (radiusZ * 1.32f * Mathf.Sin(pitch * Mathf.Deg2Rad)) / tanV + radiusZ * 0.42f;
            float dist = Mathf.Clamp(Mathf.Max(distH, distV), RegionZoomThreshold + 6f, MaxDistance);

            DesiredTarget = new Vector3(worldBounds.center.x, worldBounds.center.y * 0.45f, worldBounds.center.z - 2.4f);
            DesiredYawDeg = DefaultYawDeg;
            DesiredPitchDeg = pitch;
            DesiredDistance = dist;
            if (immediate) SnapImmediate();
        }

        public void FocusRegion(RegionPlatform3D region, float aspect, bool immediate = false)
        {
            float safeAspect = Mathf.Clamp(aspect, 0.5f, 3.5f);
            float tanV = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * safeAspect;

            float rx = Mathf.Max(region.SizeXZ.x * 0.58f, 4.5f);
            float rz = Mathf.Max(region.SizeXZ.y * 0.62f, 4.0f);
            float pitch = 42f;
            float dist = Mathf.Clamp(Mathf.Max(rx / tanH, (rz * 1.15f) / tanV) + 6.5f, RoomZoomThreshold + 4f, RegionZoomThreshold - 4f);

            DesiredTarget = new Vector3(region.Center.x, region.BaseY + 1.4f, region.Center.z);
            DesiredPitchDeg = pitch;
            DesiredDistance = dist;
            if (immediate) SnapImmediate();
        }

        public void FocusRoom(Vector3 roomPos, float distance = DefaultRoomDistance, bool immediate = false)
        {
            DesiredTarget = roomPos;
            DesiredDistance = Mathf.Clamp(distance, MinDistance, MaxDistance);
            DesiredPitchDeg = Mathf.Clamp(DesiredPitchDeg, 26f, 54f);
            if (immediate) SnapImmediate();
        }

        public void OrbitBy(float deltaYawDeg, float deltaPitchDeg)
        {
            DesiredYawDeg = NormalizeAngle(DesiredYawDeg + deltaYawDeg);
            DesiredPitchDeg = Mathf.Clamp(DesiredPitchDeg + deltaPitchDeg, MinPitchDeg, MaxPitchDeg);
        }

        /// <summary>
        /// Pans <see cref="DesiredTarget"/> on the horizontal ground plane by screen-fraction deltas
        /// (+X right, +Y down), scaled by viewport aspect and camera pitch so center-screen motion matches 1:1.
        /// </summary>
        public void PanGround(float screenDxFraction, float screenDyFraction, float aspect = 1f)
        {
            float yawRad = DesiredYawDeg * Mathf.Deg2Rad;
            Vector3 right = new Vector3(Mathf.Cos(yawRad), 0f, Mathf.Sin(yawRad));
            Vector3 forward = new Vector3(-Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
            float safeAspect = Mathf.Clamp(aspect, 0.5f, 3.5f);
            float spanV = DesiredDistance * Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad) * 2.0f;
            float sinPitch = Mathf.Max(Mathf.Sin(DesiredPitchDeg * Mathf.Deg2Rad), 0.25f);
            DesiredTarget += (-right * (screenDxFraction * safeAspect) + forward * (screenDyFraction / sinPitch)) * spanV;
        }

        /// <summary>
        /// Pans <see cref="DesiredTarget"/> on the horizontal plane <c>y = DesiredTarget.y</c> so the ground point
        /// under <paramref name="prevCanvasPos"/> stays under <paramref name="currCanvasPos"/> while dragging.
        /// Falls back to <see cref="PanGround"/> if either ray grazes or points above the horizon.
        /// </summary>
        public void PanGroundDrag(Vector2 prevCanvasPos, Vector2 currCanvasPos, Vector2 canvasSize)
        {
            if (canvasSize.x <= 1f || canvasSize.y <= 1f) return;
            Vector3 before = DesiredTarget;
            if (TryIntersectDesiredGroundPlane(prevCanvasPos, canvasSize, out Vector3 prevHit)
                && TryIntersectDesiredGroundPlane(currCanvasPos, canvasSize, out Vector3 currHit))
            {
                DesiredTarget += prevHit - currHit;
            }
            else
            {
                Vector2 delta = currCanvasPos - prevCanvasPos;
                PanGround(delta.x / canvasSize.x, delta.y / canvasSize.y, canvasSize.x / canvasSize.y);
            }
            // A grab follows the pointer at once: move the drawn target by the same step, so the smoothing in
            // Tick does not leave the grabbed point trailing behind a moving pointer (about 90 px at 1000 px/s).
            Target += DesiredTarget - before;
        }

        public void PanByWorldDelta(Vector3 delta)
        {
            DesiredTarget += delta;
        }

        public void ZoomByFactor(float factor)
        {
            if (factor <= 0f) return;
            // factor > 1 zooms IN (smaller distance), matching 2D view's convention!
            DesiredDistance = Mathf.Clamp(DesiredDistance / factor, MinDistance, MaxDistance);
        }

        /// <summary>
        /// Zooms by <paramref name="factor"/> (&gt; 1 zooms in) while keeping the ground point under
        /// <paramref name="canvasPos"/> pinned under the pointer when the ray hits the target ground plane.
        /// </summary>
        public void ZoomTowardCanvasPos(Vector2 canvasPos, Vector2 canvasSize, float factor)
        {
            if (factor <= 0f) return;
            float nextDist = Mathf.Clamp(DesiredDistance / factor, MinDistance, MaxDistance);
            if (Mathf.Approximately(nextDist, DesiredDistance)) return;

            bool hadHit = TryIntersectDesiredGroundPlane(canvasPos, canvasSize, out Vector3 worldBefore);
            DesiredDistance = nextDist;
            if (hadHit && TryIntersectDesiredGroundPlane(canvasPos, canvasSize, out Vector3 worldAfter))
            {
                DesiredTarget += worldBefore - worldAfter;
            }
        }

        /// <summary>
        /// Intersects the ray from <paramref name="canvasPos"/> (in the desired camera pose) with the horizontal
        /// plane <c>y = DesiredTarget.y</c>. Returns false when the ray points near or above the horizon.
        /// </summary>
        public bool TryIntersectDesiredGroundPlane(Vector2 canvasPos, Vector2 canvasSize, out Vector3 worldPoint)
        {
            if (canvasSize.x <= 1f || canvasSize.y <= 1f)
            {
                worldPoint = Vector3.zero;
                return false;
            }
            Ray ray = DesiredCanvasToRay(canvasPos, canvasSize);
            if (ray.direction.y >= -0.08f)
            {
                worldPoint = Vector3.zero;
                return false;
            }
            float t = (DesiredTarget.y - ray.origin.y) / ray.direction.y;
            float maxT = Mathf.Max(DesiredDistance * 6f, 200f);
            if (t <= 0f || t > maxT)
            {
                worldPoint = Vector3.zero;
                return false;
            }
            worldPoint = ray.origin + ray.direction * t;
            worldPoint.y = DesiredTarget.y;
            return true;
        }

        private Ray DesiredCanvasToRay(Vector2 canvasPos, Vector2 canvasSize)
        {
            float aspect = canvasSize.x / Mathf.Max(canvasSize.y, 1f);
            float tanHalfFov = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            float ndcX = (canvasPos.x / Mathf.Max(canvasSize.x, 1f)) * 2f - 1f;
            float ndcY = 1f - (canvasPos.y / Mathf.Max(canvasSize.y, 1f)) * 2f;
            Vector3 localDir = new Vector3(ndcX * tanHalfFov * aspect, ndcY * tanHalfFov, 1f).normalized;
            Vector3 worldDir = DesiredRotation * localDir;
            return new Ray(DesiredPosition, worldDir);
        }

        public void SetDistance(float distance, bool immediate = false)
        {
            DesiredDistance = Mathf.Clamp(distance, MinDistance, MaxDistance);
            if (immediate) SnapImmediate();
        }

        public void ClampTarget(Bounds worldBounds)
        {
            DesiredTarget = ClampToBounds(DesiredTarget, worldBounds);
            // Target only leaves the bounds when a pan drag moved it directly (PanGroundDrag).
            Target = ClampToBounds(Target, worldBounds);
        }

        private static Vector3 ClampToBounds(Vector3 p, Bounds worldBounds)
        {
            const float pad = 18f;
            return new Vector3(
                Mathf.Clamp(p.x, worldBounds.min.x - pad, worldBounds.max.x + pad),
                Mathf.Clamp(p.y, 0f, worldBounds.max.y + 10f),
                Mathf.Clamp(p.z, worldBounds.min.z - pad, worldBounds.max.z + pad));
        }

        public void SnapImmediate()
        {
            Target = DesiredTarget;
            YawDeg = DesiredYawDeg;
            PitchDeg = DesiredPitchDeg;
            Distance = DesiredDistance;
        }

        /// <summary>Advances smooth camera interpolation by <paramref name="dt"/> seconds. Returns true if moved.</summary>
        public bool Tick(float dt)
        {
            float t = dt <= 0f ? 1f : (1f - Mathf.Exp(-DampLambda * Mathf.Min(dt, 0.1f)));
            Vector3 nextTarget = Vector3.Lerp(Target, DesiredTarget, t);
            float nextYaw = Mathf.LerpAngle(YawDeg, DesiredYawDeg, t);
            float nextPitch = Mathf.Lerp(PitchDeg, DesiredPitchDeg, t);
            float nextDist = Mathf.Lerp(Distance, DesiredDistance, t);

            bool moved = (nextTarget - Target).sqrMagnitude > 1e-6f
                || Mathf.Abs(Mathf.DeltaAngle(YawDeg, nextYaw)) > 1e-4f
                || Mathf.Abs(nextPitch - PitchDeg) > 1e-4f
                || Mathf.Abs(nextDist - Distance) > 1e-4f;

            if (!moved)
            {
                SnapImmediate();
                return false;
            }

            Target = nextTarget;
            YawDeg = NormalizeAngle(nextYaw);
            PitchDeg = nextPitch;
            Distance = nextDist;
            return true;
        }

        /// <summary>Applies this orbit state to a Unity <see cref="Camera"/>.</summary>
        public void ApplyTo(Camera camera)
        {
            camera.fieldOfView = FovDeg;
            camera.nearClipPlane = 0.4f;
            camera.farClipPlane = 600f;
            camera.transform.SetPositionAndRotation(Position, Rotation);
        }

        /// <summary>
        /// Projects a 3D world point into canvas-local UI Toolkit coordinates (+X right, +Y down) using pure camera
        /// math (works identically in runtime and EditMode tests). Returns false if behind the camera.
        /// </summary>
        public bool WorldToCanvas(Vector3 worldPos, Vector2 canvasSize, out Vector2 canvasPos, out float eyeDepth)
        {
            Vector3 camPos = Position;
            Quaternion camRot = Rotation;
            Vector3 local = Quaternion.Inverse(camRot) * (worldPos - camPos);
            eyeDepth = local.z;
            if (eyeDepth <= 0.1f || canvasSize.x <= 1f || canvasSize.y <= 1f)
            {
                canvasPos = Vector2.zero;
                return false;
            }
            float aspect = canvasSize.x / canvasSize.y;
            float tanHalfFov = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            float ndcX = local.x / (eyeDepth * tanHalfFov * aspect);
            float ndcY = local.y / (eyeDepth * tanHalfFov);
            canvasPos = new Vector2(
                (ndcX * 0.5f + 0.5f) * canvasSize.x,
                (0.5f - ndcY * 0.5f) * canvasSize.y);
            return true;
        }

        /// <summary>Constructs a world-space ray from a canvas-local point (+X right, +Y down).</summary>
        public Ray CanvasToRay(Vector2 canvasPos, Vector2 canvasSize)
        {
            float aspect = canvasSize.x / Mathf.Max(canvasSize.y, 1f);
            float tanHalfFov = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            float ndcX = (canvasPos.x / Mathf.Max(canvasSize.x, 1f)) * 2f - 1f;
            float ndcY = 1f - (canvasPos.y / Mathf.Max(canvasSize.y, 1f)) * 2f;
            Vector3 localDir = new Vector3(ndcX * tanHalfFov * aspect, ndcY * tanHalfFov, 1f).normalized;
            Vector3 worldDir = Rotation * localDir;
            return new Ray(Position, worldDir);
        }

        /// <summary>Finds the closest room node within <paramref name="maxScreenRadiusPx"/> of <paramref name="canvasPos"/>.</summary>
        public int FindRoomAtCanvasPos(
            RoomGraphLayout3DResult layout3D,
            Vector2 canvasPos,
            Vector2 canvasSize,
            float maxScreenRadiusPx = 18f)
        {
            float bestSq = maxScreenRadiusPx * maxScreenRadiusPx;
            float bestDepth = float.MaxValue;
            int bestMap = -1;
            foreach (var kv in layout3D.Positions)
            {
                if (!WorldToCanvas(kv.Value, canvasSize, out Vector2 sp, out float depth)) continue;
                float dx = sp.x - canvasPos.x;
                float dy = sp.y - canvasPos.y;
                float sq = dx * dx + dy * dy;
                if (sq <= bestSq)
                {
                    if (sq < bestSq - 1f || (Mathf.Abs(sq - bestSq) <= 1f && depth < bestDepth))
                    {
                        bestSq = sq;
                        bestDepth = depth;
                        bestMap = kv.Key;
                    }
                }
            }
            return bestMap;
        }

        private static float NormalizeAngle(float deg)
        {
            deg %= 360f;
            if (deg > 180f) deg -= 360f;
            if (deg < -180f) deg += 360f;
            return deg;
        }
    }
}
