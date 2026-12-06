// FFXU (lane B137, room-graph-3d): procedural 3D Spira diorama, region plateaus, 3D room nodes, and lock-colored 3D links.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Renders the 3D Room Graph scene on its own layer (<see cref="Layer"/>) with its own URP Base camera
    /// (<see cref="CameraDepth"/>) so the live game continues running underneath while open, and costs zero per frame
    /// when closed or switched to 2D mode.
    /// </summary>
    internal sealed class RoomGraphScene3D : IDisposable
    {
        public const int Layer = 29;
        public const float CameraDepth = 50f;

        private static readonly Color32 BgSeaColor = new Color32(0x05, 0x11, 0x1a, 255);
        private static readonly Color32 OceanCenter = new Color32(0x09, 0x20, 0x2f, 255);
        private static readonly Color32 OceanEdge = new Color32(0x05, 0x11, 0x1a, 255);
        private static readonly Color32 GridLineCol = new Color32(0x1b, 0x45, 0x54, 62);
        private static readonly Color32 MainlandRidgeCol = new Color32(0x16, 0x39, 0x46, 255);
        private static readonly Color32 CoastShallowCol = new Color32(0x1a, 0x56, 0x66, 115);
        private static readonly Color32 CurrentGold = new Color32(0xff, 0xd8, 0x6b, 255);
        private static readonly Color32 CurrentHaloCol = new Color32(0xff, 0xd8, 0x6b, 128);
        private static readonly Color32 CursorCyan = new Color32(0x5c, 0xfa, 0xeb, 240);
        private static readonly Color32 SelectGold = new Color32(0xff, 0xd8, 0x7a, 240);
        private static readonly Color32 HoverWhite = new Color32(0xff, 0xff, 0xff, 235);
        private static readonly Color32 RefusedRed = new Color32(0xf2, 0x4b, 0x54, 255);
        private static readonly Color32 RefusedRingCol = new Color32(0xff, 0x4d, 0x56, 210);

        // Lock-state link colors (distinct across Open / Locked / Unknown and two-way vs one-way).
        private static readonly Color32 LinkOpenTwoWay = new Color32(0x52, 0xe0, 0xd4, 255);
        private static readonly Color32 LinkOpenOneWay = new Color32(0xf5, 0xc9, 0x5d, 255);
        private static readonly Color32 LinkLocked = new Color32(0xf4, 0x58, 0x52, 255);
        private static readonly Color32 LinkUnknown = new Color32(0x88, 0xa2, 0xb4, 255);
        private static readonly Color32 LinkHiInOneWay = new Color32(0x7c, 0xb8, 0xff, 255);

        // Connected mainland backbone pairs for stylized Spira continental terrain bridges.
        private static readonly (string A, string B)[] MainlandBridges =
        {
            ("luca", "miihen"),
            ("miihen", "mushroom-rock"),
            ("mushroom-rock", "djose"),
            ("djose", "moonflow"),
            ("moonflow", "guadosalam"),
            ("guadosalam", "thunder-plains"),
            ("thunder-plains", "macalania"),
            ("macalania", "bevelle"),
            ("macalania", "calm-lands"),
            ("bevelle", "calm-lands"),
            ("calm-lands", "gagazet"),
            ("gagazet", "zanarkand"),
        };

        private GameObject? _root;
        private Camera? _camera;
        private Material? _opaqueMat;
        private Material? _transparentMat;

        private Mesh? _terrainMesh;
        private Mesh? _gridMesh;
        private Mesh? _nodesOpaqueMesh;
        private Mesh? _overlayTransMesh;

        private bool _built;
        private bool _active;

        // Reusable mesh-building buffers (zero steady-state GC allocation).
        private readonly MeshBuilder _opaqueBuf = new MeshBuilder(16384);
        private readonly MeshBuilder _transBuf = new MeshBuilder(16384);
        private readonly HashSet<int> _focusNeighbors = new HashSet<int>();

        public bool IsActive => _active;
        public Camera? Camera => _camera;
        public double LastDynamicBuildMs { get; private set; }
        internal Mesh? TerrainMesh => _terrainMesh;
        internal Mesh? NodesOpaqueMesh => _nodesOpaqueMesh;

        public void EnsureBuilt()
        {
            if (_built) return;
            _built = true;

            _root = new GameObject("FFXU Room Graph 3D") { layer = Layer, hideFlags = HideFlags.DontSave };

            var camGo = new GameObject("Room Graph 3D Camera") { layer = Layer, hideFlags = HideFlags.DontSave };
            camGo.transform.SetParent(_root.transform, false);
            _camera = camGo.AddComponent<Camera>();
            _camera.cullingMask = 1 << Layer;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = BgSeaColor;
            _camera.depth = CameraDepth;
            _camera.allowHDR = false;
            _camera.allowMSAA = true;
            _camera.fieldOfView = RoomGraphOrbitCamera.FovDeg;
            _camera.nearClipPlane = 0.4f;
            _camera.farClipPlane = 600f;
            _camera.enabled = false;

            var add = _camera.GetUniversalAdditionalCameraData();
            add.renderType = CameraRenderType.Base;
            add.renderPostProcessing = false;
            add.renderShadows = false;
            add.requiresDepthOption = CameraOverrideOption.Off;
            add.requiresColorOption = CameraOverrideOption.Off;
            add.antialiasing = AntialiasingMode.None;

            _opaqueMat = CreateMaterial("RoomGraph3DOpaque", "Universal Render Pipeline/Unlit");
            _transparentMat = CreateMaterial("RoomGraph3DTransparent", "Universal Render Pipeline/Unlit");

            _terrainMesh = CreateSubObject("Spira Terrain", _opaqueMat, out _);
            _gridMesh = CreateSubObject("Spira Ocean Grid", _transparentMat, out _);
            _nodesOpaqueMesh = CreateSubObject("Room Graph Nodes & Links", _opaqueMat, out _);
            _overlayTransMesh = CreateSubObject("Room Graph Overlays", _transparentMat, out _);

            HideFromWorldCamera();
            _root.SetActive(false);
        }

        private static Material CreateMaterial(string resourceName, string fallbackShader)
        {
            Shader? shader = Resources.Load<Shader>(resourceName);
            if (shader == null) shader = Shader.Find(fallbackShader);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = resourceName, hideFlags = HideFlags.HideAndDontSave };
            return mat;
        }

        private Mesh CreateSubObject(string name, Material mat, out MeshRenderer renderer)
        {
            var go = new GameObject(name) { layer = Layer, hideFlags = HideFlags.DontSave };
            go.transform.SetParent(_root!.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            mf.sharedMesh = mesh;
            return mesh;
        }

        public static void HideFromWorldCamera()
        {
            if (StateView3D.ClassicCamera is { } world)
                world.cullingMask &= ~(1 << Layer);
        }

        public void SetActive(bool active)
        {
            if (active && !_built) EnsureBuilt();
            _active = active;
            if (_root != null) _root.SetActive(active);
            if (_camera != null) _camera.enabled = active;
            if (active) HideFromWorldCamera();
        }

        /// <summary>Aligns the 3D camera viewport to the canvas region below the top bar.</summary>
        public void SyncCamera(RoomGraphOrbitCamera orbit, float topBarHeight, float panelHeight)
        {
            if (_camera == null) return;
            orbit.ApplyTo(_camera);
            float hFrac = panelHeight > 10f
                ? Mathf.Clamp01((panelHeight - topBarHeight) / panelHeight)
                : 1f;
            var targetRect = new Rect(0f, 0f, 1f, Mathf.Max(hFrac, 0.25f));
            if (_camera.rect != targetRect) _camera.rect = targetRect;
        }

        /// <summary>Builds the static stylized 3D Spira terrain, ocean, continental bridges, and region plateaus.</summary>
        public void RebuildStaticTerrain(RoomGraphLayout3DResult layout3D)
        {
            EnsureBuilt();
            _opaqueBuf.Clear();
            _transBuf.Clear();

            Bounds wb = layout3D.WorldBounds;
            Vector3 c = wb.center;
            float spanX = Mathf.Max(wb.size.x * 2.8f, 360f);
            float spanZ = Mathf.Max(wb.size.z * 2.8f, 300f);

            // 1. Stylized ocean plane with radial coastal-to-deep-sea gradient seamlessly blending into BgSeaColor.
            AddOceanPlane(_opaqueBuf, c.x, c.z, spanX, spanZ);

            // 2. Nautical coordinate grid slightly above ocean Y=0.
            AddOceanGrid(_transBuf, c.x, c.z, Mathf.Max(wb.size.x * 1.45f, 190f), Mathf.Max(wb.size.z * 1.45f, 150f), step: 10f, y: 0.04f);

            // 3. Mainland continental bridges between neighbouring mainland regions.
            for (int i = 0; i < MainlandBridges.Length; i++)
            {
                var (idA, idB) = MainlandBridges[i];
                if (!layout3D.RegionsById.TryGetValue(idA, out var regA)
                    || !layout3D.RegionsById.TryGetValue(idB, out var regB))
                    continue;
                AddLandBridge(_opaqueBuf, regA, regB);
            }

            // 4. Region 3D plateaus (beveled islands/terraces for grounded regions; floating decks for Airship/Sin/Ships).
            for (int i = 0; i < layout3D.Regions.Count; i++)
            {
                var reg = layout3D.Regions[i];
                if (RoomGraphLayout3D.IsFloatingRegion(reg.Info.Id))
                    AddFloatingDeck(_opaqueBuf, _transBuf, reg);
                else
                    AddGroundedPlateau(_opaqueBuf, _transBuf, reg);
            }

            _opaqueBuf.ApplyTo(_terrainMesh!);
            _transBuf.ApplyTo(_gridMesh!);
        }

        /// <summary>Rebuilds the dynamic 3D room nodes, vertical stems, exit arcs, one-way cones, and focus halos.</summary>
        public void RebuildDynamicGraph(
            RoomGraphModel model,
            RoomGraphLayout3DResult layout3D,
            RoomGraphLiveState live,
            int hoveredMap,
            int selectedMap,
            int cursorMap)
        {
            if (!_built) EnsureBuilt();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();

            _opaqueBuf.Clear();
            _transBuf.Clear();
            _focusNeighbors.Clear();

            int focusMap = hoveredMap >= 0 ? hoveredMap : (selectedMap >= 0 ? selectedMap : cursorMap);
            bool dimmed = focusMap >= 0;
            string focusRegion = focusMap >= 0 && model.RoomsByMap.TryGetValue(focusMap, out var froom) ? froom.RegionId : "";
            string currentRegion = live.CurrentMap >= 0 && model.RoomsByMap.TryGetValue(live.CurrentMap, out var croom) ? croom.RegionId : "";

            // 1. Region glowing borders (highlighting current region & focused region).
            for (int i = 0; i < layout3D.Regions.Count; i++)
            {
                var reg = layout3D.Regions[i];
                bool isCur = reg.Info.Id == currentRegion;
                bool isFoc = reg.Info.Id == focusRegion;
                bool airshipUnlocked = AirshipDestinationTable.HasRegionUnlock(reg.Info.Id, live.AirshipDestinations);
                Color accent = reg.Info.Color;
                Color32 rimCol = isCur
                    ? new Color32(CurrentGold.r, CurrentGold.g, CurrentGold.b, 225)
                    : (isFoc
                        ? ToColor32(accent, 225)
                        : ToColor32(accent, airshipUnlocked ? (byte)175 : (byte)115));
                float borderW = isCur || isFoc ? 0.24f : 0.14f;
                AddChamferedRing(_transBuf, reg.Center.x, reg.BaseY + 0.08f, reg.Center.z,
                    reg.SizeXZ.x * 0.5f, reg.SizeXZ.y * 0.5f, borderW, rimCol);
            }

            // 2. Edges: collect focused neighbors first, draw non-focused in translucent batch and focused in opaque tubes.
            var edges = model.Edges;
            var pos = layout3D.Positions;
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (focusMap >= 0 && (e.From == focusMap || e.To == focusMap))
                    _focusNeighbors.Add(e.From == focusMap ? e.To : e.From);
            }

            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (!pos.TryGetValue(e.From, out Vector3 a) || !pos.TryGetValue(e.To, out Vector3 b)) continue;
                bool incident = focusMap >= 0 && (e.From == focusMap || e.To == focusMap);
                ExitLockState lockState = live.EvaluateEdge(model, e);

                if (incident)
                {
                    Color32 col = EdgeHighlightColor(e, focusMap, lockState);
                    float radius = e.CrossRegion ? 0.12f : 0.14f;
                    AddArcTube(_opaqueBuf, a, b, e.CrossRegion, radius, col, arrow: !e.TwoWay, arrowScale: 1.35f);
                }
                else
                {
                    Color32 baseCol = EdgeBaseColor(e, lockState);
                    byte alpha = dimmed
                        ? (e.CrossRegion ? (byte)36 : (byte)48)
                        : (e.CrossRegion ? (byte)112 : (byte)185);
                    var col = new Color32(baseCol.r, baseCol.g, baseCol.b, alpha);
                    float width = e.CrossRegion ? 0.085f : 0.105f;
                    AddArcRibbon(_transBuf, a, b, e.CrossRegion, width, col, arrow: !e.TwoWay, arrowScale: 0.95f);
                }
            }

            // 3. Room nodes, stems, and selection/current/refused rings.
            var rooms = model.Rooms;
            for (int i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                if (!pos.TryGetValue(room.Map, out Vector3 p)) continue;

                float baseY = layout3D.RegionsById.TryGetValue(room.RegionId, out var reg) ? reg.BaseY : 0.5f;
                bool isCurrent = room.Map == live.CurrentMap;
                bool isHovered = room.Map == hoveredMap;
                bool isSelected = room.Map == selectedMap;
                bool isCursor = room.Map == cursorMap;
                bool isNeighbor = dimmed && _focusNeighbors.Contains(room.Map);
                bool isRefused = live.IsRefused(room.Map);
                RoomVisitState visit = live.VisitStateOf(room.Map);

                Color accent = RoomGraphRegions.ByRegionId(room.RegionId).Color;
                Color nodeCol;
                if (isCurrent)
                {
                    nodeCol = CurrentGold;
                }
                else if (isRefused)
                {
                    nodeCol = RefusedRed;
                }
                else
                {
                    // Confirmed visited rooms shine at full region saturation; unrecorded rooms sit slightly desaturated.
                    nodeCol = visit == RoomVisitState.Visited
                        ? accent
                        : Color.Lerp(accent, new Color(0.26f, 0.36f, 0.42f, 1f), 0.48f);
                    if (dimmed && !isHovered && !isSelected && !isCursor && !isNeighbor)
                        nodeCol = Color.Lerp(nodeCol, new Color(0.08f, 0.15f, 0.20f, 1f), 0.52f);
                    else if (isHovered || isSelected || isCursor || isNeighbor)
                        nodeCol = Color.Lerp(nodeCol, Color.white, 0.28f);
                }

                float radius = isCurrent ? 0.54f
                    : (isSelected || isCursor || isHovered ? 0.46f
                    : (isNeighbor ? 0.40f
                    : (visit == RoomVisitState.Visited ? 0.36f : 0.31f)));

                // Thin vertical stem from plateau up to the node so 3D height reads clearly.
                Color32 stemCol = isCurrent
                    ? new Color32(CurrentGold.r, CurrentGold.g, CurrentGold.b, 195)
                    : (isRefused
                        ? new Color32(RefusedRed.r, RefusedRed.g, RefusedRed.b, 160)
                        : ToColor32(nodeCol, dimmed && !isNeighbor && !isHovered && !isSelected && !isCursor ? (byte)55 : (byte)115));
                AddVerticalStem(_transBuf, p.x, baseY + 0.04f, p.y - radius * 0.7f, p.z, 0.045f, stemCol);

                // 3D faceted crystal/octahedron room node.
                AddCrystalNode(_opaqueBuf, p, radius, ToColor32(nodeCol, 255));

                // Status rings in the transparent overlay batch.
                if (isCurrent)
                {
                    AddCircleRing(_transBuf, p, radius + 0.36f, 0.11f, CurrentGold, 20);
                    AddCircleRing(_transBuf, new Vector3(p.x, baseY + 0.10f, p.z), radius + 0.55f, 0.14f, CurrentHaloCol, 20);
                    AddVerticalStem(_transBuf, p.x, p.y + radius, p.y + radius + 1.85f, p.z, 0.06f, CurrentHaloCol);
                }
                if (isRefused)
                {
                    AddCircleRing(_transBuf, new Vector3(p.x, p.y - radius * 0.15f, p.z), radius + 0.24f, 0.10f, RefusedRingCol, 14);
                }
                if (isSelected)
                {
                    AddCircleRing(_transBuf, p, isCurrent ? radius + 0.62f : radius + 0.30f, 0.12f, SelectGold, 20);
                }
                if (isCursor && !isSelected)
                {
                    AddCircleRing(_transBuf, p, isCurrent ? radius + 0.64f : radius + 0.34f, 0.12f, CursorCyan, 20);
                }
                if (isHovered && !isCursor)
                {
                    AddCircleRing(_transBuf, p, isCurrent ? radius + 0.68f : radius + 0.36f, 0.11f, HoverWhite, 20);
                }
            }

            _opaqueBuf.ApplyTo(_nodesOpaqueMesh!);
            _transBuf.ApplyTo(_overlayTransMesh!);
            LastDynamicBuildMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        private static Color32 EdgeBaseColor(RoomEdge e, ExitLockState lockState)
        {
            return lockState switch
            {
                ExitLockState.Locked => LinkLocked,
                ExitLockState.Unknown => LinkUnknown,
                _ => e.TwoWay ? LinkOpenTwoWay : LinkOpenOneWay,
            };
        }

        private static Color32 EdgeHighlightColor(RoomEdge e, int focusMap, ExitLockState lockState)
        {
            if (lockState == ExitLockState.Locked) return LinkLocked;
            if (lockState == ExitLockState.Unknown) return new Color32(0xb8, 0xcc, 0xda, 255);
            if (e.TwoWay) return LinkOpenTwoWay;
            return e.From == focusMap ? LinkOpenOneWay : LinkHiInOneWay;
        }

        // ---- Procedural Geometry Builders -------------------------------------------------------------------------------

        private static void AddOceanPlane(MeshBuilder mb, float cx, float cz, float spanX, float spanZ)
        {
            const int rings = 3;
            const int segs = 24;
            int centerIdx = mb.AddVertex(new Vector3(cx, 0f, cz), Vector3.up, OceanCenter);
            int prevStart = -1;
            for (int r = 1; r <= rings; r++)
            {
                float frac = (float)r / rings;
                float rx = spanX * 0.5f * frac;
                float rz = spanZ * 0.5f * frac;
                Color32 col = Color32.Lerp(OceanCenter, OceanEdge, frac * frac);
                int ringStart = mb.VertexCount;
                for (int s = 0; s < segs; s++)
                {
                    float a = (s / (float)segs) * Mathf.PI * 2f;
                    mb.AddVertex(new Vector3(cx + Mathf.Cos(a) * rx, 0f, cz + Mathf.Sin(a) * rz), Vector3.up, col);
                }
                if (r == 1)
                {
                    for (int s = 0; s < segs; s++)
                        mb.AddTri(centerIdx, ringStart + (s + 1) % segs, ringStart + s);
                }
                else
                {
                    for (int s = 0; s < segs; s++)
                    {
                        int next = (s + 1) % segs;
                        mb.AddQuad(prevStart + s, prevStart + next, ringStart + next, ringStart + s);
                    }
                }
                prevStart = ringStart;
            }
        }

        private static void AddOceanGrid(MeshBuilder mb, float cx, float cz, float spanX, float spanZ, float step, float y)
        {
            float minX = Mathf.Floor((cx - spanX * 0.5f) / step) * step;
            float maxX = Mathf.Ceil((cx + spanX * 0.5f) / step) * step;
            float minZ = Mathf.Floor((cz - spanZ * 0.5f) / step) * step;
            float maxZ = Mathf.Ceil((cz + spanZ * 0.5f) / step) * step;
            const float halfW = 0.055f;

            for (float x = minX; x <= maxX; x += step)
            {
                AddFlatStrip(mb, new Vector3(x, y, minZ), new Vector3(x, y, maxZ), halfW, GridLineCol);
            }
            for (float z = minZ; z <= maxZ; z += step)
            {
                AddFlatStrip(mb, new Vector3(minX, y, z), new Vector3(maxX, y, z), halfW, GridLineCol);
            }
        }

        private static void AddLandBridge(MeshBuilder mb, RegionPlatform3D a, RegionPlatform3D b)
        {
            Vector3 pa = new Vector3(a.Center.x, Mathf.Min(a.BaseY, b.BaseY) * 0.42f, a.Center.z);
            Vector3 pb = new Vector3(b.Center.x, Mathf.Min(a.BaseY, b.BaseY) * 0.42f, b.Center.z);
            Vector3 dir = pb - pa;
            float len = new Vector2(dir.x, dir.z).magnitude;
            if (len < 0.5f) return;
            Vector3 side = new Vector3(-dir.z, 0f, dir.x).normalized;
            float topHalfW = 1.6f;
            float botHalfW = 3.2f;

            Vector3 aLTop = pa - side * topHalfW;
            Vector3 aRTop = pa + side * topHalfW;
            Vector3 bLTop = pb - side * topHalfW;
            Vector3 bRTop = pb + side * topHalfW;

            Vector3 aLBot = new Vector3(pa.x - side.x * botHalfW, 0.01f, pa.z - side.z * botHalfW);
            Vector3 aRBot = new Vector3(pa.x + side.x * botHalfW, 0.01f, pa.z + side.z * botHalfW);
            Vector3 bLBot = new Vector3(pb.x - side.x * botHalfW, 0.01f, pb.z - side.z * botHalfW);
            Vector3 bRBot = new Vector3(pb.x + side.x * botHalfW, 0.01f, pb.z + side.z * botHalfW);

            Color32 shore = new Color32(0x13, 0x35, 0x42, 255);
            mb.AddFlatQuad(aLTop, aRTop, bRTop, bLTop, MainlandRidgeCol);
            mb.AddFlatQuad(aLBot, aLTop, bLTop, bLBot, shore);
            mb.AddFlatQuad(aRTop, aRBot, bRBot, bRTop, shore);
        }

        private static void AddGroundedPlateau(MeshBuilder opaque, MeshBuilder trans, RegionPlatform3D reg)
        {
            float hx = reg.SizeXZ.x * 0.5f;
            float hz = reg.SizeXZ.y * 0.5f;
            float topY = reg.BaseY;
            float skirtExpand = 1.15f;

            Color accent = reg.Info.Color;
            Color32 topCol = ToColor32(new Color(
                Mathf.Lerp(0.11f, accent.r, 0.26f),
                Mathf.Lerp(0.22f, accent.g, 0.26f),
                Mathf.Lerp(0.28f, accent.b, 0.26f), 1f), 255);
            Color32 sideCol = ToColor32(new Color(
                Mathf.Lerp(0.12f, accent.r, 0.18f),
                Mathf.Lerp(0.28f, accent.g, 0.18f),
                Mathf.Lerp(0.34f, accent.b, 0.18f), 1f), 255);

            // Chamfered 8-vertex octagon footprint (gives a natural stylized island/terrace silhouette).
            Span<Vector2> topPoly = stackalloc Vector2[8];
            Span<Vector2> botPoly = stackalloc Vector2[8];
            FillChamferedRect(topPoly, hx, hz);
            FillChamferedRect(botPoly, hx + skirtExpand, hz + skirtExpand);

            float cx = reg.Center.x, cz = reg.Center.z;
            int centerIdx = opaque.AddVertex(new Vector3(cx, topY, cz), Vector3.up, topCol);
            int topStart = opaque.VertexCount;
            for (int i = 0; i < 8; i++)
                opaque.AddVertex(new Vector3(cx + topPoly[i].x, topY, cz + topPoly[i].y), Vector3.up, topCol);
            for (int i = 0; i < 8; i++)
                opaque.AddTri(centerIdx, topStart + i, topStart + (i + 1) % 8);

            // Sloped terrain skirt from ocean Y=0 up to BaseY.
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) % 8;
                Vector3 t0 = new Vector3(cx + topPoly[i].x, topY, cz + topPoly[i].y);
                Vector3 t1 = new Vector3(cx + topPoly[next].x, topY, cz + topPoly[next].y);
                Vector3 b0 = new Vector3(cx + botPoly[i].x, 0.01f, cz + botPoly[i].y);
                Vector3 b1 = new Vector3(cx + botPoly[next].x, 0.01f, cz + botPoly[next].y);
                opaque.AddFlatQuad(t0, b0, b1, t1, sideCol);
            }

            // Soft translucent coastal shallow halo at water level.
            AddChamferedRing(trans, cx, 0.05f, cz, hx + skirtExpand + 0.45f, hz + skirtExpand + 0.45f, 0.55f, CoastShallowCol);
        }

        private static void AddFloatingDeck(MeshBuilder opaque, MeshBuilder trans, RegionPlatform3D reg)
        {
            float hx = reg.SizeXZ.x * 0.5f;
            float hz = reg.SizeXZ.y * 0.5f;
            float topY = reg.BaseY;
            float botY = Mathf.Max(0.12f, topY - 0.38f);

            Color accent = reg.Info.Color;
            Color32 topCol = ToColor32(new Color(
                Mathf.Lerp(0.11f, accent.r, 0.28f),
                Mathf.Lerp(0.20f, accent.g, 0.28f),
                Mathf.Lerp(0.26f, accent.b, 0.28f), 1f), 255);
            Color32 hullCol = ToColor32(new Color(
                Mathf.Lerp(0.06f, accent.r, 0.18f),
                Mathf.Lerp(0.12f, accent.g, 0.18f),
                Mathf.Lerp(0.17f, accent.b, 0.18f), 1f), 255);

            Span<Vector2> topPoly = stackalloc Vector2[8];
            Span<Vector2> botPoly = stackalloc Vector2[8];
            FillChamferedRect(topPoly, hx, hz);
            FillChamferedRect(botPoly, hx * 0.88f, hz * 0.88f);

            float cx = reg.Center.x, cz = reg.Center.z;
            int centerIdx = opaque.AddVertex(new Vector3(cx, topY, cz), Vector3.up, topCol);
            int topStart = opaque.VertexCount;
            for (int i = 0; i < 8; i++)
                opaque.AddVertex(new Vector3(cx + topPoly[i].x, topY, cz + topPoly[i].y), Vector3.up, topCol);
            for (int i = 0; i < 8; i++)
                opaque.AddTri(centerIdx, topStart + i, topStart + (i + 1) % 8);

            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) % 8;
                Vector3 t0 = new Vector3(cx + topPoly[i].x, topY, cz + topPoly[i].y);
                Vector3 t1 = new Vector3(cx + topPoly[next].x, topY, cz + topPoly[next].y);
                Vector3 b0 = new Vector3(cx + botPoly[i].x, botY, cz + botPoly[i].y);
                Vector3 b1 = new Vector3(cx + botPoly[next].x, botY, cz + botPoly[next].y);
                opaque.AddFlatQuad(t0, b0, b1, t1, hullCol);
            }

            // Vertical holographic tether to ocean surface for high-altitude regions (Airship / Sin).
            if (topY > 1.0f)
            {
                Color32 tether = ToColor32(accent, 90);
                AddVerticalStem(trans, cx, 0.05f, botY, cz, 0.08f, tether);
                AddCircleRing(trans, new Vector3(cx, 0.06f, cz), Mathf.Min(hx, hz) * 0.55f, 0.16f, tether, 18);
            }
        }

        private static void FillChamferedRect(Span<Vector2> poly, float hx, float hz)
        {
            float c = Mathf.Min(hx, hz) * 0.24f;
            poly[0] = new Vector2(-hx + c,  hz);
            poly[1] = new Vector2( hx - c,  hz);
            poly[2] = new Vector2( hx,      hz - c);
            poly[3] = new Vector2( hx,     -hz + c);
            poly[4] = new Vector2( hx - c, -hz);
            poly[5] = new Vector2(-hx + c, -hz);
            poly[6] = new Vector2(-hx,     -hz + c);
            poly[7] = new Vector2(-hx,      hz - c);
        }

        private static void AddChamferedRing(MeshBuilder mb, float cx, float y, float cz, float hx, float hz, float width, Color32 col)
        {
            Span<Vector2> outer = stackalloc Vector2[8];
            Span<Vector2> inner = stackalloc Vector2[8];
            FillChamferedRect(outer, hx, hz);
            FillChamferedRect(inner, Mathf.Max(0.2f, hx - width), Mathf.Max(0.2f, hz - width));
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) % 8;
                Vector3 o0 = new Vector3(cx + outer[i].x, y, cz + outer[i].y);
                Vector3 o1 = new Vector3(cx + outer[next].x, y, cz + outer[next].y);
                Vector3 i0 = new Vector3(cx + inner[i].x, y, cz + inner[i].y);
                Vector3 i1 = new Vector3(cx + inner[next].x, y, cz + inner[next].y);
                int v0 = mb.AddVertex(o0, Vector3.up, col);
                int v1 = mb.AddVertex(o1, Vector3.up, col);
                int v2 = mb.AddVertex(i1, Vector3.up, col);
                int v3 = mb.AddVertex(i0, Vector3.up, col);
                mb.AddQuad(v0, v1, v2, v3);
            }
        }

        private static void AddCrystalNode(MeshBuilder mb, Vector3 center, float r, Color32 col)
        {
            // 6-sided bipyramid (12 crisp shaded triangles, reads like a luminous FFX save-sphere crystal in 3D).
            const int sides = 6;
            Vector3 top = center + new Vector3(0f, r * 1.18f, 0f);
            Vector3 bot = center + new Vector3(0f, -r * 1.18f, 0f);
            Span<Vector3> eq = stackalloc Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = (i / (float)sides) * Mathf.PI * 2f;
                eq[i] = center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                mb.AddFlatTri(top, eq[next], eq[i], col);
                mb.AddFlatTri(bot, eq[i], eq[next], col);
            }
        }

        private static void AddCircleRing(MeshBuilder mb, Vector3 center, float radius, float thickness, Color32 col, int segments)
        {
            float rIn = Mathf.Max(0.05f, radius - thickness * 0.5f);
            float rOut = radius + thickness * 0.5f;
            int start = mb.VertexCount;
            for (int i = 0; i < segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                mb.AddVertex(new Vector3(center.x + ca * rOut, center.y, center.z + sa * rOut), Vector3.up, col);
                mb.AddVertex(new Vector3(center.x + ca * rIn, center.y, center.z + sa * rIn), Vector3.up, col);
            }
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                int o0 = start + i * 2;
                int i0 = o0 + 1;
                int o1 = start + next * 2;
                int i1 = o1 + 1;
                mb.AddQuad(o0, o1, i1, i0);
            }
        }

        private static void AddVerticalStem(MeshBuilder mb, float x, float y0, float y1, float z, float halfW, Color32 col)
        {
            if (y1 <= y0 + 0.02f) return;
            // Two crossed quads so stem is visible from every orbit azimuth.
            int a0 = mb.AddVertex(new Vector3(x - halfW, y0, z), Vector3.forward, col);
            int a1 = mb.AddVertex(new Vector3(x + halfW, y0, z), Vector3.forward, col);
            int a2 = mb.AddVertex(new Vector3(x + halfW, y1, z), Vector3.forward, col);
            int a3 = mb.AddVertex(new Vector3(x - halfW, y1, z), Vector3.forward, col);
            mb.AddQuad(a0, a1, a2, a3);

            int b0 = mb.AddVertex(new Vector3(x, y0, z - halfW), Vector3.right, col);
            int b1 = mb.AddVertex(new Vector3(x, y0, z + halfW), Vector3.right, col);
            int b2 = mb.AddVertex(new Vector3(x, y1, z + halfW), Vector3.right, col);
            int b3 = mb.AddVertex(new Vector3(x, y1, z - halfW), Vector3.right, col);
            mb.AddQuad(b0, b1, b2, b3);
        }

        private static void AddFlatStrip(MeshBuilder mb, Vector3 a, Vector3 b, float halfW, Color32 col)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            Vector3 perp = new Vector3(-d.z / len, 0f, d.x / len) * halfW;
            int v0 = mb.AddVertex(a - perp, Vector3.up, col);
            int v1 = mb.AddVertex(a + perp, Vector3.up, col);
            int v2 = mb.AddVertex(b + perp, Vector3.up, col);
            int v3 = mb.AddVertex(b - perp, Vector3.up, col);
            mb.AddQuad(v0, v1, v2, v3);
        }

        private static Vector3 ArcControlPoint(Vector3 a, Vector3 b, bool crossRegion)
        {
            float dist = Vector3.Distance(a, b);
            float lift = crossRegion
                ? Mathf.Clamp(dist * 0.16f + 1.2f, 1.8f, 9.5f)
                : Mathf.Clamp(dist * 0.10f + 0.35f, 0.45f, 2.2f);
            Vector3 mid = (a + b) * 0.5f;
            mid.y = Mathf.Max(a.y, b.y) + lift;
            return mid;
        }

        private static Vector3 EvalQuadBezier(Vector3 a, Vector3 ctrl, Vector3 b, float t)
        {
            float u = 1f - t;
            return u * u * a + 2f * u * t * ctrl + t * t * b;
        }

        private static void AddArcTube(
            MeshBuilder mb,
            Vector3 a,
            Vector3 b,
            bool crossRegion,
            float radius,
            Color32 col,
            bool arrow,
            float arrowScale)
        {
            float dist = Vector3.Distance(a, b);
            if (dist < 0.05f) return;
            Vector3 ctrl = ArcControlPoint(a, b, crossRegion);
            int segs = crossRegion ? 8 : 5;
            Span<Vector3> pts = stackalloc Vector3[9];
            for (int s = 0; s <= segs; s++)
                pts[s] = EvalQuadBezier(a, ctrl, b, s / (float)segs);

            // Build 4-sided diamond tube along the curve.
            Span<Vector3> prevRing = stackalloc Vector3[4];
            Span<Vector3> curRing = stackalloc Vector3[4];
            for (int s = 0; s <= segs; s++)
            {
                Vector3 tangent = s == 0 ? (pts[1] - pts[0]) : (s == segs ? (pts[s] - pts[s - 1]) : (pts[s + 1] - pts[s - 1]));
                if (tangent.sqrMagnitude < 1e-6f) tangent = Vector3.forward;
                else tangent.Normalize();
                Vector3 upRef = Mathf.Abs(Vector3.Dot(tangent, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
                Vector3 side = Vector3.Cross(tangent, upRef).normalized;
                Vector3 up = Vector3.Cross(side, tangent).normalized;

                curRing[0] = pts[s] + up * radius;
                curRing[1] = pts[s] + side * radius;
                curRing[2] = pts[s] - up * radius;
                curRing[3] = pts[s] - side * radius;

                if (s > 0)
                {
                    for (int f = 0; f < 4; f++)
                    {
                        int fn = (f + 1) % 4;
                        mb.AddFlatQuad(prevRing[f], prevRing[fn], curRing[fn], curRing[f], col);
                    }
                }
                for (int f = 0; f < 4; f++) prevRing[f] = curRing[f];
            }

            if (arrow)
            {
                Vector3 dir = (pts[segs] - pts[segs - 1]).normalized;
                Vector3 tip = b - dir * 0.58f;
                AddArrowCone(mb, tip, dir, 0.42f * arrowScale, 0.22f * arrowScale, col);
            }
        }

        private static void AddArcRibbon(
            MeshBuilder mb,
            Vector3 a,
            Vector3 b,
            bool crossRegion,
            float halfW,
            Color32 col,
            bool arrow,
            float arrowScale)
        {
            float dist = Vector3.Distance(a, b);
            if (dist < 0.05f) return;
            Vector3 ctrl = ArcControlPoint(a, b, crossRegion);
            int segs = crossRegion ? 7 : 4;
            Vector3 prev = a;
            Vector3 lastDir = Vector3.forward;
            for (int s = 1; s <= segs; s++)
            {
                Vector3 cur = EvalQuadBezier(a, ctrl, b, s / (float)segs);
                Vector3 d = cur - prev;
                float len = d.magnitude;
                if (len > 1e-4f)
                {
                    Vector3 dir = d / len;
                    lastDir = dir;
                    Vector3 upRef = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
                    Vector3 side = Vector3.Cross(dir, upRef).normalized * halfW;
                    int v0 = mb.AddVertex(prev - side, Vector3.up, col);
                    int v1 = mb.AddVertex(prev + side, Vector3.up, col);
                    int v2 = mb.AddVertex(cur + side, Vector3.up, col);
                    int v3 = mb.AddVertex(cur - side, Vector3.up, col);
                    mb.AddQuad(v0, v1, v2, v3);
                }
                prev = cur;
            }

            if (arrow)
            {
                Vector3 tip = b - lastDir * 0.54f;
                Vector3 upRef = Mathf.Abs(Vector3.Dot(lastDir, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
                Vector3 side = Vector3.Cross(lastDir, upRef).normalized;
                float headLen = 0.40f * arrowScale;
                float headHalfW = 0.22f * arrowScale;
                Vector3 basePt = tip - lastDir * headLen;
                int t = mb.AddVertex(tip, Vector3.up, col);
                int l = mb.AddVertex(basePt + side * headHalfW, Vector3.up, col);
                int r = mb.AddVertex(basePt - side * headHalfW, Vector3.up, col);
                mb.AddTri(t, l, r);
            }
        }

        private static void AddArrowCone(MeshBuilder mb, Vector3 tip, Vector3 dir, float length, float radius, Color32 col)
        {
            Vector3 upRef = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
            Vector3 side = Vector3.Cross(dir, upRef).normalized;
            Vector3 up = Vector3.Cross(side, dir).normalized;
            Vector3 baseCenter = tip - dir * length;

            Vector3 b0 = baseCenter + up * radius;
            Vector3 b1 = baseCenter + side * radius;
            Vector3 b2 = baseCenter - up * radius;
            Vector3 b3 = baseCenter - side * radius;

            mb.AddFlatTri(tip, b0, b1, col);
            mb.AddFlatTri(tip, b1, b2, col);
            mb.AddFlatTri(tip, b2, b3, col);
            mb.AddFlatTri(tip, b3, b0, col);
            mb.AddFlatQuad(b0, b3, b2, b1, col);
        }

        private static Color32 ToColor32(Color c, byte alpha) =>
            new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255),
                alpha);

        private static void DestroyObj(UnityEngine.Object? obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public void Dispose()
        {
            _active = false;
            if (_camera != null) _camera.enabled = false;
            DestroyObj(_root);
            DestroyObj(_terrainMesh);
            DestroyObj(_gridMesh);
            DestroyObj(_nodesOpaqueMesh);
            DestroyObj(_overlayTransMesh);
            DestroyObj(_opaqueMat);
            DestroyObj(_transparentMat);
            _root = null;
            _camera = null;
            _terrainMesh = _gridMesh = _nodesOpaqueMesh = _overlayTransMesh = null;
            _opaqueMat = _transparentMat = null;
            _built = false;
        }

        private sealed class MeshBuilder
        {
            private readonly List<Vector3> _verts;
            private readonly List<Vector3> _norms;
            private readonly List<Color32> _cols;
            private readonly List<int> _tris;

            public int VertexCount => _verts.Count;

            public MeshBuilder(int capacity)
            {
                _verts = new List<Vector3>(capacity);
                _norms = new List<Vector3>(capacity);
                _cols = new List<Color32>(capacity);
                _tris = new List<int>(capacity * 2);
            }

            public void Clear()
            {
                _verts.Clear();
                _norms.Clear();
                _cols.Clear();
                _tris.Clear();
            }

            public int AddVertex(Vector3 p, Vector3 n, Color32 c)
            {
                int idx = _verts.Count;
                _verts.Add(p);
                _norms.Add(n);
                _cols.Add(c);
                return idx;
            }

            public void AddTri(int a, int b, int c)
            {
                _tris.Add(a);
                _tris.Add(b);
                _tris.Add(c);
            }

            public void AddQuad(int a, int b, int c, int d)
            {
                _tris.Add(a); _tris.Add(b); _tris.Add(c);
                _tris.Add(a); _tris.Add(c); _tris.Add(d);
            }

            public void AddFlatTri(Vector3 a, Vector3 b, Vector3 c, Color32 col)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-10f) n = Vector3.up;
                else n.Normalize();
                int i0 = AddVertex(a, n, col);
                int i1 = AddVertex(b, n, col);
                int i2 = AddVertex(c, n, col);
                AddTri(i0, i1, i2);
            }

            public void AddFlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 col)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-10f) n = Vector3.up;
                else n.Normalize();
                int i0 = AddVertex(a, n, col);
                int i1 = AddVertex(b, n, col);
                int i2 = AddVertex(c, n, col);
                int i3 = AddVertex(d, n, col);
                AddQuad(i0, i1, i2, i3);
            }

            public void ApplyTo(Mesh mesh)
            {
                mesh.Clear(keepVertexLayout: false);
                mesh.SetVertices(_verts);
                mesh.SetNormals(_norms);
                mesh.SetColors(_cols);
                mesh.SetTriangles(_tris, 0, calculateBounds: true);
            }
        }
    }
}
