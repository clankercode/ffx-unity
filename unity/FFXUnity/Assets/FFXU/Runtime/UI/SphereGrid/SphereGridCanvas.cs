#nullable enable
using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>
    /// High-performance batched GPU-mesh renderer for the Sphere Grid canvas (zero Painter2D, zero per-frame heap
    /// allocations). Renders back-to-front: darkened atmospheric vignette (or authentic vanilla space backdrop),
    /// optional character-region clouds, constellation cluster rings, true curved &amp; straight edges with
    /// active/other-character traversal glow, animated Move &amp; Sweep preview ribbons, luminous crystal node orbs
    /// with crisp icons &amp; activation satellites, all joined characters' markers, and cursor/inspect reticles.
    /// </summary>
    internal sealed class SphereGridCanvas : IDisposable
    {
        private const int MaxVertsPerChunk = 44000; // < UI Toolkit's 65,535 ushort limit
        private const int MaxIndicesPerChunk = 96000;
        private const int InitialLinkPoolCapacity = 16384;
        private const int MaxLinkPoolCapacity = 65536;
        internal const float MaxChordErrorPx = 0.20f;
        internal const float MaxSegmentAngleRad = 0.45f;
        internal const float MaxMiterRatio = 1.6f;
        internal const int MaxArcSegments = 128;
        internal const int MaxRingSegments = 192;
        private const int MaxStripPoints = MaxRingSegments + 1;

        // Cached unit-circle tables by segment count (built lazily once per distinct segment count).
        private static readonly Vector2[]?[] s_unitCircles = new Vector2[MaxRingSegments + 1][];

        // High-contrast link palette (preserving FFX colour meanings across Remastered and Classic looks).
        internal static readonly Color EdgeBaseColor = new Color(0.56f, 0.84f, 0.90f, 0.90f);
        internal static readonly Color EdgeLockColor = new Color(0.98f, 0.34f, 0.42f, 0.96f);
        internal static readonly Color EdgeClassicBaseColor = new Color(0.60f, 0.76f, 1.00f, 0.92f);
        internal static readonly Color EdgeClassicLockColor = new Color(1.00f, 0.38f, 0.44f, 0.96f);
        private static readonly Color ClusterRingRemastered = new Color(0.46f, 0.76f, 0.82f, 0.34f);
        private static readonly Color ClusterRingClassic = new Color(0.52f, 0.62f, 0.92f, 0.34f);
        private static readonly Color GoldAccent = new Color(0.96f, 0.82f, 0.48f, 1f);
        private static readonly Color SweepEmerald = new Color(0.34f, 0.94f, 0.66f, 1f);
        private static readonly Color PreviewWarn = new Color(0.98f, 0.54f, 0.38f, 1f);
        private static readonly Color CursorReticleColor = new Color(1.00f, 0.90f, 0.54f, 1f);
        private static readonly Color HoverReticleColor = new Color(0.68f, 0.92f, 0.88f, 0.85f);

        private readonly SphereGridIconAtlas _atlas = new SphereGridIconAtlas();
        private readonly SphereGridVanillaBackdrop _vanilla = new SphereGridVanillaBackdrop();

        // Reusable chunk buffers (allocated once, zero per-frame allocations).
        private readonly Vertex[] _verts = new Vertex[MaxVertsPerChunk];
        private readonly ushort[] _indices = new ushort[MaxIndicesPerChunk];
        private NativeArray<Vertex> _nativeVerts;
        private NativeArray<ushort> _nativeIndices;
        private int _vertCount;
        private int _indexCount;

        // Per-link lazy tessellation & unit-miter cache keyed by (board, GeometryVersion, scale).
        // Panning at constant zoom reuses scaled points and unit miters with zero trig or miter math per frame.
        private SphereGridBoard? _linkCacheBoard;
        private ulong _linkCacheGeomVer;
        private float _linkCacheScale = -1f;
        private int _linkCacheEpoch;
        private readonly int[] _linkEpoch = new int[SphereGridBoard.MaxLinks];
        private readonly int[] _linkOffset = new int[SphereGridBoard.MaxLinks];
        private readonly int[] _linkCount = new int[SphereGridBoard.MaxLinks];
        private Vector2[] _linkPtsPool = new Vector2[InitialLinkPoolCapacity];
        private Vector2[] _linkMiterPool = new Vector2[InitialLinkPoolCapacity];
        private int _linkPoolUsed;

        // Reusable scratch arrays for fast O(1) route/sweep lookup and continuous strip generation during Draw.
        private readonly byte[] _sweepNodeMark = new byte[SphereGridBoard.MaxNodes];
        private readonly byte[] _routeLinkMark = new byte[SphereGridBoard.MaxLinks];
        private readonly byte[] _nodeJoinKind = new byte[SphereGridBoard.MaxNodes]; // 1 = activeLit, 2 = pendingMove
        private readonly Vector2[] _clusterPosScratch = new Vector2[SphereGridBoard.MaxClusters];
        private readonly ushort[] _clusterKindScratch = new ushort[SphereGridBoard.MaxClusters];
        private readonly Vector2[] _arcPts = new Vector2[MaxArcSegments + 1];
        private readonly Vector2[] _stripTangents = new Vector2[MaxStripPoints];
        private readonly Vector2[] _stripOffsets = new Vector2[MaxStripPoints];
        private readonly int[] _sameNodeStack = new int[SphereGridBoard.MaxCharacters];

        internal SphereGridCanvas()
        {
        }

        internal SphereGridIconAtlas Atlas => _atlas;
        internal SphereGridVanillaBackdrop VanillaBackdrop => _vanilla;
        internal int LastVertexCount { get; private set; }
        internal int LastIndexCount { get; private set; }
        internal int LastFlushCount { get; private set; }
        internal int LastLinkCacheHits { get; private set; }
        internal int LastLinkCacheMisses { get; private set; }
        internal double LastDrawMs { get; private set; }

        internal bool PollVanillaReady(bool wantVanilla, int texSet)
        {
            if (!wantVanilla) return false;
            _vanilla.EnsureLoaded(texSet);
            return _vanilla.PollReady();
        }

        internal static float NodeRadiusForScale(float scale)
        {
            return Mathf.Clamp(scale * 9.5f, 3.2f, 25f);
        }

        internal struct DrawParams
        {
            internal Rect Area;
            internal Vector2 Center;
            internal float Scale;
            internal Vector2 Origin;
            internal float AnimTime;
            internal bool Classic;
            internal bool VanillaBg;
            internal bool ShowRegions;
            internal int ActiveChr;
            internal int CursorNode;
            internal int HoveredNode;
            internal int InspectedNode;
            internal bool InMoveOrItemTarget;
            internal bool PreviewAffordable;
            internal int[]? PreviewRouteLinks;
            internal SweepPlan? PreviewSweep;
            internal SphereGridRegionMap? Regions;
        }

        internal void Draw(MeshGenerationContext context, SphereGridBoard board, in DrawParams p)
        {
            if (p.Area.width <= 1f || p.Area.height <= 1f) return;
            long drawStart = System.Diagnostics.Stopwatch.GetTimestamp();
            LastVertexCount = 0;
            LastIndexCount = 0;
            LastFlushCount = 0;
            LastLinkCacheHits = 0;
            LastLinkCacheMisses = 0;

            var atlasTex = _atlas.Texture;
            Rect uvWhite = _atlas.CellUv(SphereGridIconAtlas.CellWhite);
            Rect uvOrb = _atlas.CellUv(SphereGridIconAtlas.CellOrb);
            Rect uvGlow = _atlas.CellUv(SphereGridIconAtlas.CellGlow);
            Rect uvRingThin = _atlas.CellUv(SphereGridIconAtlas.CellRingThin);
            Rect uvRingBold = _atlas.CellUv(SphereGridIconAtlas.CellRingBold);
            Rect uvEdge = _atlas.CellUv(SphereGridIconAtlas.CellEdgeRibbon);
            Rect uvLink = _atlas.CellUv(SphereGridIconAtlas.CellEdgeLink);
            Rect uvDash = _atlas.CellUv(SphereGridIconAtlas.CellRouteDash);
            Rect uvPip = _atlas.CellUv(SphereGridIconAtlas.CellPip);

            // 1. Backdrop layer (either authentic vanilla space backdrop OR darkened atmospheric vignette over menu blur).
            _vertCount = 0;
            _indexCount = 0;
            if (p.VanillaBg)
            {
                int cc = Math.Min(board.ClusterCount, SphereGridBoard.MaxClusters);
                for (int i = 0; i < cc; i++)
                {
                    _clusterPosScratch[i] = new Vector2(board.Clusters[i].X, board.Clusters[i].Y);
                    _clusterKindScratch[i] = board.Clusters[i].MahoKind;
                }
                _vanilla.EnsureLoaded(board.TexSet);
                _vanilla.Draw(context, p.Area, p.Center, p.Scale, p.Origin, p.AnimTime,
                    _clusterPosScratch, _clusterKindScratch, cc);
            }
            else
            {
                // Batch the 4 scrim quads directly into the main atlasTex mesh so only 1 flush runs at the end.
                DrawDarkenedScrim(context, atlasTex, uvWhite, p.Area, p.Classic);
            }

            if (board.NodeCount <= 0)
            {
                Flush(context, atlasTex);
                LastDrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - drawStart) * 1000.0
                    / System.Diagnostics.Stopwatch.Frequency;
                return;
            }

            // Prepare fast O(1) lookup masks for route preview links & sweep target nodes.
            PreparePreviewMasks(board, p.PreviewRouteLinks, p.PreviewSweep);

            float nodeRadius = NodeRadiusForScale(p.Scale);
            float pulse = 0.5f + 0.5f * Mathf.Sin(p.AnimTime * 4.5f);
            float slowPulse = 0.5f + 0.5f * Mathf.Sin(p.AnimTime * 2.4f);

            // 2. Optional Character Regions overlay (soft translucent territory clouds per cluster, ideal when zoomed out).
            if (p.ShowRegions && p.Regions != null)
            {
                DrawRegionClouds(context, atlasTex, board, p.Regions, in p, uvGlow, uvEdge);
            }

            // 3. Subtle architectural constellation cluster rings (fixed screen-space crisp polygons).
            DrawClusterRings(context, atlasTex, board, in p, uvEdge);

            // 4. All Sphere Grid links (true circular arcs + straight segments, with active & party traversal glow).
            DrawLinks(context, atlasTex, board, in p, uvEdge, uvLink, uvGlow, pulse);

            // 5. Animated route preview ribbon (when inspecting a node or choosing a Move target).
            if (p.PreviewRouteLinks != null && p.PreviewRouteLinks.Length > 0)
            {
                DrawPreviewRoute(context, atlasTex, board, in p, uvEdge, uvDash, pulse);
            }

            // 6. All nodes (sweep halos, selectable pulses, orbs, crisp icons, activation satellite pips).
            DrawNodes(context, atlasTex, board, in p, nodeRadius, pulse, slowPulse,
                uvOrb, uvGlow, uvRingThin, uvRingBold, uvPip);

            // 7. All joined characters' position markers (concentric rings when sharing a node).
            DrawCharacterMarkers(context, atlasTex, board, in p, nodeRadius, slowPulse, uvGlow, uvRingBold, uvRingThin);

            // 8. Hovered, Inspected, and Cursor reticles on top.
            DrawReticles(context, atlasTex, board, in p, nodeRadius, pulse, uvGlow, uvRingThin, uvRingBold);

            Flush(context, atlasTex);
            LastDrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - drawStart) * 1000.0
                / System.Diagnostics.Stopwatch.Frequency;
        }

        private void PreparePreviewMasks(SphereGridBoard board, int[]? routeLinks, SweepPlan? sweep)
        {
            int nc = Math.Min(board.NodeCount, SphereGridBoard.MaxNodes);
            int lc = Math.Min(board.LinkCount, SphereGridBoard.MaxLinks);
            Array.Clear(_sweepNodeMark, 0, nc);
            Array.Clear(_routeLinkMark, 0, lc);

            if (routeLinks != null)
            {
                for (int i = 0; i < routeLinks.Length; i++)
                {
                    int li = routeLinks[i];
                    if ((uint)li < (uint)lc) _routeLinkMark[li] = 1;
                }
            }

            if (sweep != null)
            {
                for (int i = 0; i < sweep.AllLights.Count; i++)
                {
                    int n = sweep.AllLights[i].Node;
                    if ((uint)n < (uint)nc) _sweepNodeMark[n] = 1; // will redeem
                }
                for (int i = 0; i < sweep.SkippedDark.Count; i++)
                {
                    int n = sweep.SkippedDark[i].Node;
                    if ((uint)n < (uint)nc && _sweepNodeMark[n] == 0) _sweepNodeMark[n] = 2; // skipped (no sphere)
                }
            }
        }

        private void DrawDarkenedScrim(MeshGenerationContext context, Texture2D tex, Rect uvWhite, Rect area, bool classic)
        {
            float w = area.width;
            float h = area.height;
            float cx = w * 0.5f;
            float cy = h * 0.5f;
            float u = uvWhite.x + uvWhite.width * 0.5f;
            float v = uvWhite.y + uvWhite.height * 0.5f;
            var uv = new Vector2(u, v);

            // Classic look uses a 100% opaque navy scrim so raw unblurred 3D actors never bleed through.
            // Remastered look over FieldMenuBackdrop uses a rich darkened vignette so nodes & paths pop cleanly.
            Color32 centerCol = classic
                ? (Color32)new Color(0.02f, 0.035f, 0.10f, 1.0f)
                : (Color32)new Color(0.02f, 0.055f, 0.085f, 0.64f);
            Color32 edgeCol = classic
                ? (Color32)new Color(0.01f, 0.018f, 0.065f, 1.0f)
                : (Color32)new Color(0.012f, 0.026f, 0.048f, 0.86f);

            // 4 quadrants meeting at center gives a smooth radial vignette in 4 quads (16 verts).
            PushGradientQuad(context, tex,
                new Vector2(0, 0), new Vector2(cx, 0), new Vector2(cx, cy), new Vector2(0, cy),
                edgeCol, edgeCol, centerCol, edgeCol, uv);
            PushGradientQuad(context, tex,
                new Vector2(cx, 0), new Vector2(w, 0), new Vector2(w, cy), new Vector2(cx, cy),
                edgeCol, edgeCol, edgeCol, centerCol, uv);
            PushGradientQuad(context, tex,
                new Vector2(0, cy), new Vector2(cx, cy), new Vector2(cx, h), new Vector2(0, h),
                edgeCol, centerCol, edgeCol, edgeCol, uv);
            PushGradientQuad(context, tex,
                new Vector2(cx, cy), new Vector2(w, cy), new Vector2(w, h), new Vector2(cx, h),
                centerCol, edgeCol, edgeCol, edgeCol, uv);
        }

        private void DrawRegionClouds(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            SphereGridRegionMap regions, in DrawParams p, Rect uvGlow, Rect uvEdge)
        {
            // Strongest when zoomed out (bird's-eye strategic map), with a clear floor so toggling Regions ON stays visible at medium/close zoom.
            float zoomVis = Mathf.Clamp(1.45f - p.Scale * 0.42f, 0.22f, 1.0f);

            float pad = 260f * p.Scale + 40f;
            float minX = -pad, maxX = p.Area.width + pad;
            float minY = -pad, maxY = p.Area.height + pad;

            if (board.ClusterCount > 0)
            {
                for (int c = 0; c < board.ClusterCount; c++)
                {
                    int owner = regions.OwnerOfCluster(c);
                    if (owner < 0 || owner >= SphereGridBoard.MaxCharacters) continue;
                    var cl = board.Clusters[c];
                    Vector2 at = MapPt(cl.X, cl.Y, p.Center, p.Scale, p.Origin);
                    if (at.x < minX || at.x > maxX || at.y < minY || at.y > maxY) continue;

                    Color col = SphereGridBoard.CharacterColor(owner);
                    float r = ClusterRadiusWorld(cl.MahoKind) * p.Scale * 1.45f;
                    r = Mathf.Clamp(r, 24f, 340f);
                    Color cloud = new Color(col.r, col.g, col.b, 0.24f * zoomVis);
                    PushSprite(context, tex, at, r, uvGlow, cloud);
                    Color ring = new Color(col.r, col.g, col.b, 0.34f * zoomVis);
                    PushPolygonRing(context, tex, at, r * 0.68f, 2.0f, uvEdge, ring);
                }
            }
            else
            {
                // Fallback when synthetic test boards have no clusters: draw subtle halo per node.
                float r = Mathf.Clamp(p.Scale * 48f, 16f, 90f);
                for (int i = 0; i < board.NodeCount; i++)
                {
                    int owner = regions.OwnerOfNode(i);
                    if (owner < 0) continue;
                    Vector2 at = MapPt(board.Nodes[i].X, board.Nodes[i].Y, p.Center, p.Scale, p.Origin);
                    if (at.x < -r || at.x > p.Area.width + r || at.y < -r || at.y > p.Area.height + r) continue;
                    Color col = SphereGridBoard.CharacterColor(owner);
                    PushSprite(context, tex, at, r, uvGlow, new Color(col.r, col.g, col.b, 0.14f * zoomVis));
                }
            }
        }

        private void DrawClusterRings(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            in DrawParams p, Rect uvEdge)
        {
            if (board.ClusterCount <= 0) return;
            Color ringCol = p.Classic ? ClusterRingClassic : ClusterRingRemastered;
            if (p.ShowRegions) ringCol.a *= 0.65f;
            float stroke = Mathf.Clamp(1.55f + p.Scale * 0.25f, 1.6f, 2.2f);

            for (int i = 0; i < board.ClusterCount; i++)
            {
                var cl = board.Clusters[i];
                float r = ClusterRadiusWorld(cl.MahoKind) * p.Scale;
                if (r < 6f) continue;
                Vector2 at = MapPt(cl.X, cl.Y, p.Center, p.Scale, p.Origin);
                if (at.x < -r - 4f || at.x > p.Area.width + r + 4f || at.y < -r - 4f || at.y > p.Area.height + r + 4f) continue;
                PushPolygonRing(context, tex, at, r, stroke, uvEdge, ringCol);
            }
        }

        internal static Vector2[] GetUnitCircle(int segments)
        {
            int segs = Mathf.Clamp(segments, 3, MaxRingSegments);
            var cached = s_unitCircles[segs];
            if (cached != null) return cached;
            var pts = new Vector2[segs];
            float step = (Mathf.PI * 2f) / segs;
            for (int k = 0; k < segs; k++)
            {
                float a = k * step;
                pts[k] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            s_unitCircles[segs] = pts;
            return pts;
        }

        private void PushPolygonRing(MeshGenerationContext context, Texture2D tex, Vector2 center, float radius,
            float strokeWidth, Rect uvEdge, Color color)
        {
            if (strokeWidth <= 0f) return;
            int segs = ArcSegmentCount(radius, Mathf.PI * 2f, strokeWidth * 0.5f, MaxChordErrorPx, MaxRingSegments);
            if (segs < 3) segs = 3;
            Vector2[] unit = GetUnitCircle(segs);
            // Regular polygon exact miter half-width = (strokeWidth / 2) / cos(PI / segs): zero trig or miter loop per frame.
            float halfW = (strokeWidth * 0.5f) / Mathf.Max(Mathf.Cos(Mathf.PI / segs), 0.5f);
            float rOut = radius + halfW;
            float rIn = Mathf.Max(0f, radius - halfW);

            EnsureCapacity(context, tex, segs * 2, segs * 6);
            int baseV = _vertCount;
            Color32 tint = color;
            float uMid = uvEdge.x + uvEdge.width * 0.5f;
            var uv0 = new Vector2(uMid, uvEdge.y);
            var uv1 = new Vector2(uMid, uvEdge.y + uvEdge.height);
            float cx = center.x;
            float cy = center.y;

            for (int k = 0; k < segs; k++)
            {
                Vector2 u = unit[k];
                _verts[_vertCount++] = new Vertex
                {
                    position = new Vector3(cx + u.x * rOut, cy + u.y * rOut, Vertex.nearZ),
                    uv = uv0,
                    tint = tint,
                };
                _verts[_vertCount++] = new Vertex
                {
                    position = new Vector3(cx + u.x * rIn, cy + u.y * rIn, Vertex.nearZ),
                    uv = uv1,
                    tint = tint,
                };
            }
            for (int k = 0; k < segs; k++)
            {
                int next = k + 1 == segs ? 0 : k + 1;
                ushort a0 = (ushort)(baseV + k * 2);
                ushort a1 = (ushort)(a0 + 1);
                ushort b0 = (ushort)(baseV + next * 2);
                ushort b1 = (ushort)(b0 + 1);
                _indices[_indexCount++] = a0;
                _indices[_indexCount++] = b0;
                _indices[_indexCount++] = b1;
                _indices[_indexCount++] = a0;
                _indices[_indexCount++] = b1;
                _indices[_indexCount++] = a1;
            }
        }

        private static float ClusterRadiusWorld(ushort mahoKind)
        {
            // FFX cluster rings have small/medium/large radii in ~60..145 world units.
            switch (mahoKind & 7)
            {
                case 0: return 68f;
                case 1: return 88f;
                case 2: return 112f;
                case 3: return 134f;
                case 4: return 78f;
                case 5: return 98f;
                case 6: return 120f;
                default: return 86f;
            }
        }

        private void DrawLinks(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            in DrawParams p, Rect uvEdge, Rect uvLink, Rect uvGlow, float pulse)
        {
            int activeMask = (p.ActiveChr >= 0 && p.ActiveChr < SphereGridBoard.MaxCharacters) ? (1 << p.ActiveChr) : 0;
            Color activeChrCol = SphereGridBoard.CharacterColor(p.ActiveChr);
            Color baseCol = p.Classic ? EdgeClassicBaseColor : EdgeBaseColor;
            Color lockCol = p.Classic ? EdgeClassicLockColor : EdgeLockColor;
            float baseWidth = Mathf.Clamp(p.Scale * 3.8f, 3.0f, 7.6f);
            float lockWidth = Mathf.Clamp(p.Scale * 4.4f, 3.4f, 8.6f);
            float litCoreWidth = Mathf.Clamp(p.Scale * 3.8f, 2.8f, 8.0f);
            float litGlowWidth = litCoreWidth * 2.35f;
            float otherWidth = Mathf.Clamp(p.Scale * 3.2f, 2.5f, 6.4f);
            float conservativeHalfW = litGlowWidth * 0.5f;
            float cullPad = 60f;
            float scale = p.Scale;
            Vector2 panOffset = p.Origin - p.Center * scale;
            BeginLinkCacheFrame(board, scale);
            int nc = Math.Min(board.NodeCount, SphereGridBoard.MaxNodes);
            Array.Clear(_nodeJoinKind, 0, nc);

            for (int j = 0; j < board.LinkCount; j++)
            {
                var link = board.Links[j];
                if (link.A >= board.NodeCount || link.B >= board.NodeCount) continue;

                var na = board.Nodes[link.A];
                var nb = board.Nodes[link.B];
                Vector2 sa = new Vector2(panOffset.x + na.X * scale, panOffset.y + na.Y * scale);
                Vector2 sb = new Vector2(panOffset.x + nb.X * scale, panOffset.y + nb.Y * scale);

                // Quick bounding-box cull (generous pad for curved arcs).
                float arcPad = link.HasAnchor ? Mathf.Max(cullPad, Vector2.Distance(sa, sb) * 0.7f) : cullPad;
                if (Mathf.Max(sa.x, sb.x) < -arcPad || Mathf.Min(sa.x, sb.x) > p.Area.width + arcPad
                    || Mathf.Max(sa.y, sb.y) < -arcPad || Mathf.Min(sa.y, sb.y) > p.Area.height + arcPad)
                    continue;

                bool activeLit = (link.Travelled & activeMask) != 0;
                bool pendingMove = (link.Flags & BoardLink.FlagPendingMove) != 0;
                int otherMask = link.Travelled & ~activeMask & 0x7f;

                ResolveLinkStrip(board, j, scale, conservativeHalfW, out var ptsBuf, out var miterBuf, out int start, out int ptCount);

                if (pendingMove)
                {
                    Color glow = new Color(GoldAccent.r, GoldAccent.g, GoldAccent.b, 0.45f + 0.25f * pulse);
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, litGlowWidth, uvEdge, glow);
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, litCoreWidth, uvEdge, GoldAccent);
                    _nodeJoinKind[link.A] = 2;
                    _nodeJoinKind[link.B] = 2;
                }
                else if (activeLit)
                {
                    // Vivid glowing ribbon for edges traversed by the active character!
                    Color glow = new Color(activeChrCol.r, activeChrCol.g, activeChrCol.b, 0.44f);
                    Color core = Color.Lerp(activeChrCol, Color.white, 0.36f);
                    core.a = 0.98f;
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, litGlowWidth, uvEdge, glow);
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, litCoreWidth, uvEdge, core);
                    if (_nodeJoinKind[link.A] == 0) _nodeJoinKind[link.A] = 1;
                    if (_nodeJoinKind[link.B] == 0) _nodeJoinKind[link.B] = 1;
                }
                else if (otherMask != 0)
                {
                    // Clear secondary colored ribbon for edges traversed by other party members.
                    Color blended = BlendCharacterMaskColor(otherMask);
                    Color glow = new Color(blended.r, blended.g, blended.b, 0.34f);
                    Color core = Color.Lerp(blended, Color.white, 0.22f);
                    core.a = 0.90f;
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, otherWidth * 1.9f, uvEdge, glow);
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, otherWidth, uvEdge, core);
                }
                else
                {
                    bool lockBlocked = (link.Flags & BoardLink.FlagLockBlocked) != 0
                        || IsNodeLock(board, link.A) || IsNodeLock(board, link.B);
                    PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset,
                        lockBlocked ? lockWidth : baseWidth, uvLink, lockBlocked ? lockCol : baseCol);
                }
            }

            // Round glow join caps at empty sockets on active/pending paths so sharp bends stay seamless without
            // adding redundant glow sprites beneath opaque stat/ability orbs.
            float joinR = litGlowWidth * 0.54f;
            Color activeJoinGlow = new Color(activeChrCol.r, activeChrCol.g, activeChrCol.b, 0.36f);
            Color pendingJoinGlow = new Color(GoldAccent.r, GoldAccent.g, GoldAccent.b, 0.38f + 0.18f * pulse);
            for (int i = 0; i < nc; i++)
            {
                byte jk = _nodeJoinKind[i];
                if (jk == 0 || !IsNodeEmpty(board, i)) continue;
                var n = board.Nodes[i];
                if (!n.Valid) continue;
                Vector2 at = new Vector2(panOffset.x + n.X * scale, panOffset.y + n.Y * scale);
                if (at.x < -joinR || at.x > p.Area.width + joinR || at.y < -joinR || at.y > p.Area.height + joinR)
                    continue;
                PushSprite(context, tex, at, joinR, uvGlow, jk == 2 ? pendingJoinGlow : activeJoinGlow);
            }
        }

        private void DrawPreviewRoute(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            in DrawParams p, Rect uvEdge, Rect uvDash, float pulse)
        {
            var links = p.PreviewRouteLinks;
            if (links == null || links.Length == 0) return;

            bool hasSweep = p.PreviewSweep != null && p.PreviewSweep.AllLights.Count > 0;
            Color routeColor = !p.PreviewAffordable ? PreviewWarn : (hasSweep ? SweepEmerald : GoldAccent);
            float coreW = Mathf.Clamp(p.Scale * 4.4f, 3.2f, 9.0f);
            float glowW = coreW * 2.5f;
            float dashPeriodPx = Mathf.Clamp(p.Scale * 22f, 12f, 28f);
            float uScroll = -p.AnimTime * 1.4f;
            float scale = p.Scale;
            Vector2 panOffset = p.Origin - p.Center * scale;
            BeginLinkCacheFrame(board, scale);

            for (int i = 0; i < links.Length; i++)
            {
                int li = links[i];
                if ((uint)li >= (uint)board.LinkCount) continue;
                var link = board.Links[li];
                if (link.A >= board.NodeCount || link.B >= board.NodeCount) continue;

                ResolveLinkStrip(board, li, scale, glowW * 0.5f, out var ptsBuf, out var miterBuf, out int start, out int ptCount);

                Color glow = new Color(routeColor.r, routeColor.g, routeColor.b, 0.34f + 0.16f * pulse);
                Color core = Color.Lerp(routeColor, Color.white, 0.32f);
                core.a = 0.98f;
                PushCachedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, glowW, uvEdge, glow);
                PushCachedDashedStrip(context, tex, ptsBuf, miterBuf, start, ptCount, panOffset, coreW, uvDash, core, uScroll, dashPeriodPx);
            }
        }

        private void DrawNodes(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            in DrawParams p, float nodeRadius, float pulse, float slowPulse,
            Rect uvOrb, Rect uvGlow, Rect uvRingThin, Rect uvRingBold, Rect uvPip)
        {
            float pad = nodeRadius * 2.8f + 16f;
            bool showIcons = nodeRadius >= 5.2f;
            bool showPips = nodeRadius >= 7.2f;

            for (int i = 0; i < board.NodeCount; i++)
            {
                var node = board.Nodes[i];
                if (!node.Valid) continue;

                Vector2 at = MapPt(node.X, node.Y, p.Center, p.Scale, p.Origin);
                if (at.x < -pad || at.x > p.Area.width + pad || at.y < -pad || at.y > p.Area.height + pad)
                    continue;

                bool hasKind = board.TryGetKind(node.Kind, out var kind);
                byte glyph = hasKind ? kind.Glyph : (byte)0x01;
                bool isEmpty = !hasKind || kind.IsEmpty;
                bool isLock = hasKind && kind.IsLock;
                bool isAbility = hasKind && kind.IsAbility;
                bool lit = node.IsActivatedBy(p.ActiveChr);
                bool anyLit = (node.ActMask & 0x7f) != 0;

                float r = isEmpty ? nodeRadius * 0.64f
                    : isAbility ? nodeRadius * 1.12f
                    : isLock ? nodeRadius * 0.96f
                    : nodeRadius;

                // Sweep preview halo: clearly marks every basic node that Move & Sweep will redeem!
                byte sweepMark = _sweepNodeMark[i];
                if (sweepMark == 1)
                {
                    float sr = r * (1.58f + 0.14f * pulse);
                    PushSprite(context, tex, at, sr * 1.35f, uvGlow, new Color(SweepEmerald.r, SweepEmerald.g, SweepEmerald.b, 0.42f + 0.16f * pulse));
                    PushSprite(context, tex, at, sr, uvRingBold, new Color(SweepEmerald.r, SweepEmerald.g, SweepEmerald.b, 0.95f));
                }
                else if (sweepMark == 2)
                {
                    // Skipped basic gain (missing sphere) — subtle amber ring so player sees why it stays dark.
                    PushSprite(context, tex, at, r * 1.44f, uvRingThin, new Color(PreviewWarn.r, PreviewWarn.g, PreviewWarn.b, 0.72f));
                }

                // Selectable pulse in Move Target / Item Target modes.
                if (p.InMoveOrItemTarget && node.Selectable)
                {
                    float tr = r * (1.42f + 0.12f * pulse);
                    PushSprite(context, tex, at, tr, uvRingThin, new Color(GoldAccent.r, GoldAccent.g, GoldAccent.b, 0.50f + 0.35f * pulse));
                }

                Color baseCol = SphereGridIconAtlas.GlyphColor(glyph);

                if (isEmpty)
                {
                    // Clean subtle recessed socket.
                    Color rim = new Color(baseCol.r, baseCol.g, baseCol.b, 0.68f);
                    Color core = new Color(0.06f, 0.11f, 0.16f, 0.78f);
                    PushSprite(context, tex, at, r, uvOrb, core);
                    PushSprite(context, tex, at, r * 1.04f, uvRingThin, rim);
                    continue;
                }

                if (isLock)
                {
                    // Obsidian metallic lock orb + tier-colored rim + unmistakable padlock glyph with 1..4 pips.
                    Color body = new Color(0.09f, 0.11f, 0.15f, 0.96f);
                    PushSprite(context, tex, at, r * 1.25f, uvGlow, new Color(baseCol.r, baseCol.g, baseCol.b, 0.22f));
                    PushSprite(context, tex, at, r, uvOrb, body);
                    PushSprite(context, tex, at, r * 1.04f, uvRingBold, new Color(baseCol.r, baseCol.g, baseCol.b, 0.92f));
                    if (showIcons)
                    {
                        Color iconCol = Color.Lerp(baseCol, Color.white, 0.45f);
                        iconCol.a = 0.98f;
                        PushSprite(context, tex, at, r * 0.80f, _atlas.CellUv(glyph), iconCol);
                    }
                    continue;
                }

                // Stat / Ability crystal orb.
                if (lit)
                {
                    // Radiant bloom under activated nodes!
                    Color glowCol = Color.Lerp(baseCol, SphereGridBoard.CharacterColor(p.ActiveChr), 0.25f);
                    glowCol.a = 0.38f + 0.10f * slowPulse;
                    PushSprite(context, tex, at, r * 1.75f, uvGlow, glowCol);

                    Color orbCol = Color.Lerp(baseCol, Color.white, 0.22f);
                    orbCol.a = 1f;
                    PushSprite(context, tex, at, r, uvOrb, orbCol);
                    PushSprite(context, tex, at, r * 1.05f, uvRingThin, new Color(1f, 0.96f, 0.82f, 0.72f));
                }
                else
                {
                    // Unactivated node: crisp, saturated, readable dark-jewel orb so icons stay super clear.
                    if (anyLit)
                    {
                        PushSprite(context, tex, at, r * 1.38f, uvGlow, new Color(baseCol.r, baseCol.g, baseCol.b, 0.16f));
                    }
                    Color orbCol = new Color(baseCol.r * 0.56f, baseCol.g * 0.56f, baseCol.b * 0.60f, 0.96f);
                    PushSprite(context, tex, at, r, uvOrb, orbCol);
                    PushSprite(context, tex, at, r * 1.02f, uvRingThin, new Color(baseCol.r, baseCol.g, baseCol.b, 0.65f));
                }

                // Node icon glyph centered inside the orb.
                if (showIcons && glyph <= 0x12)
                {
                    Color iconCol = lit ? Color.white : new Color(0.92f, 0.96f, 0.98f, 0.92f);
                    PushSprite(context, tex, at, r * 0.78f, _atlas.CellUv(glyph), iconCol);
                }

                // Per-character activation satellite pips around the orb perimeter.
                if (showPips && anyLit)
                {
                    int pipCount = 0;
                    for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                        if ((node.ActMask & (1 << c)) != 0) pipCount++;

                    float orbitR = r * 1.08f;
                    float pipR = Mathf.Clamp(r * 0.25f, 2.2f, 5.4f);
                    int idx = 0;
                    // Center satellite pip arc around TOP (-PI/2 in UI Toolkit Y-down coords), leaving the
                    // bottom ~115 deg clear of zoomed-in _nodeTags labels.
                    const float startAngle = -Mathf.PI * 1.18f;
                    const float arcSpan = Mathf.PI * 1.36f; // -1.18*PI .. +0.18*PI
                    float stepAngle = pipCount <= 1 ? 0f : arcSpan / (pipCount - 1);
                    for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                    {
                        if ((node.ActMask & (1 << c)) == 0) continue;
                        float ang = pipCount == 1 ? -Mathf.PI * 0.25f : startAngle + idx * stepAngle;
                        Vector2 pipPos = at + new Vector2(Mathf.Cos(ang) * orbitR, Mathf.Sin(ang) * orbitR);
                        Color cc = SphereGridBoard.CharacterColor(c);
                        PushSprite(context, tex, pipPos, pipR, uvPip, cc);
                        idx++;
                    }
                }
            }
        }

        private void DrawCharacterMarkers(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            in DrawParams p, float nodeRadius, float slowPulse, Rect uvGlow, Rect uvRingBold, Rect uvRingThin)
        {
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++) _sameNodeStack[c] = 0;

            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                var ch = board.Characters[c];
                if (ch.Node >= board.NodeCount) continue;

                // Count how many earlier joined characters stand on this same node (e.g. Expert grid start).
                int stackIndex = 0;
                for (int prev = 0; prev < c; prev++)
                    if (board.IsJoined(prev) && board.Characters[prev].Node == ch.Node) stackIndex++;

                Vector2 worldPos = CharacterWorldPosition(board, c);
                Vector2 at = MapPt(worldPos.x, worldPos.y, p.Center, p.Scale, p.Origin);
                bool active = c == p.ActiveChr;
                float ringR = Mathf.Max(nodeRadius * 1.48f, 10.5f) + stackIndex * Mathf.Clamp(nodeRadius * 0.26f, 2.5f, 5.5f);
                if (at.x < -ringR * 2.5f || at.x > p.Area.width + ringR * 2.5f
                    || at.y < -ringR * 2.5f || at.y > p.Area.height + ringR * 2.5f)
                    continue;

                Color col = SphereGridBoard.CharacterColor(c);
                if (active)
                {
                    float pulseR = ringR * (1.06f + 0.06f * slowPulse);
                    PushSprite(context, tex, at, pulseR * 1.65f, uvGlow, new Color(col.r, col.g, col.b, 0.34f));
                    PushSprite(context, tex, at, pulseR, uvRingBold, col);
                    PushSprite(context, tex, at, pulseR * 1.15f, uvRingThin, new Color(GoldAccent.r, GoldAccent.g, GoldAccent.b, 0.85f));
                }
                else
                {
                    PushSprite(context, tex, at, ringR * 1.4f, uvGlow, new Color(col.r, col.g, col.b, 0.20f));
                    PushSprite(context, tex, at, ringR, uvRingBold, new Color(col.r, col.g, col.b, 0.90f));
                }
            }
        }

        private void DrawReticles(MeshGenerationContext context, Texture2D tex, SphereGridBoard board,
            in DrawParams p, float nodeRadius, float pulse, Rect uvGlow, Rect uvRingThin, Rect uvRingBold)
        {
            // Hovered node highlight.
            if (p.HoveredNode >= 0 && p.HoveredNode < board.NodeCount && p.HoveredNode != p.InspectedNode)
            {
                var n = board.Nodes[p.HoveredNode];
                if (n.Valid)
                {
                    Vector2 at = MapPt(n.X, n.Y, p.Center, p.Scale, p.Origin);
                    float r = Mathf.Max(nodeRadius * 1.48f, 11f);
                    PushSprite(context, tex, at, r * 1.35f, uvGlow, new Color(HoverReticleColor.r, HoverReticleColor.g, HoverReticleColor.b, 0.22f));
                    PushSprite(context, tex, at, r, uvRingThin, HoverReticleColor);
                }
            }

            // Clicked / inspected node highlight.
            if (p.InspectedNode >= 0 && p.InspectedNode < board.NodeCount)
            {
                var n = board.Nodes[p.InspectedNode];
                if (n.Valid)
                {
                    Vector2 at = MapPt(n.X, n.Y, p.Center, p.Scale, p.Origin);
                    float r = Mathf.Max(nodeRadius * 1.68f, 13f) * (1.0f + 0.05f * pulse);
                    PushSprite(context, tex, at, r * 1.55f, uvGlow, new Color(GoldAccent.r, GoldAccent.g, GoldAccent.b, 0.36f));
                    PushSprite(context, tex, at, r, uvRingBold, GoldAccent);
                }
            }

            // Game's active cursor reticle.
            if (p.CursorNode >= 0 && p.CursorNode < board.NodeCount)
            {
                var n = board.Nodes[p.CursorNode];
                if (n.Valid)
                {
                    Vector2 at = MapPt(n.X, n.Y, p.Center, p.Scale, p.Origin);
                    float r = Mathf.Max(nodeRadius * 1.62f, 12.5f) * (1.0f + 0.06f * pulse);
                    PushSprite(context, tex, at, r * 1.45f, uvGlow, new Color(CursorReticleColor.r, CursorReticleColor.g, CursorReticleColor.b, 0.28f));
                    PushSprite(context, tex, at, r, uvRingBold, CursorReticleColor);
                }
            }
        }

        internal static Vector2 CharacterWorldPosition(SphereGridBoard board, int chr)
        {
            var ch = board.Characters[chr];
            if (ch.Radius > 0.01f && (Mathf.Abs(ch.WorldX) > 0.01f || Mathf.Abs(ch.WorldY) > 0.01f))
                return new Vector2(ch.WorldX, ch.WorldY);
            if (ch.Node < board.NodeCount)
                return new Vector2(board.Nodes[ch.Node].X, board.Nodes[ch.Node].Y);
            return Vector2.zero;
        }

        private static bool IsNodeLock(SphereGridBoard board, int nodeIdx)
        {
            if ((uint)nodeIdx >= (uint)board.NodeCount) return false;
            return board.TryGetKind(board.Nodes[nodeIdx].Kind, out var k) && k.IsLock;
        }

        private static bool IsNodeEmpty(SphereGridBoard board, int nodeIdx)
        {
            if ((uint)nodeIdx >= (uint)board.NodeCount) return false;
            return !board.TryGetKind(board.Nodes[nodeIdx].Kind, out var k) || k.IsEmpty;
        }

        private static Color BlendCharacterMaskColor(int mask)
        {
            float r = 0f, g = 0f, b = 0f;
            int n = 0;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if ((mask & (1 << c)) == 0) continue;
                Color cc = SphereGridBoard.CharacterColor(c);
                r += cc.r; g += cc.g; b += cc.b; n++;
            }
            if (n <= 0) return Color.white;
            float inv = 1f / n;
            return new Color(r * inv, g * inv, b * inv, 1f);
        }

        /// <summary>
        /// Computes the adaptive segment count for a circular arc of screen radius <paramref name="radiusPx"/> and
        /// angular sweep <paramref name="sweepRad"/> so the outer-edge chord sagitta error stays within
        /// <paramref name="maxErrorPx"/> pixels at any zoom level.
        /// </summary>
        internal static int ArcSegmentCount(float radiusPx, float sweepRad, float strokeHalfWidthPx,
            float maxErrorPx = MaxChordErrorPx, int maxSegments = MaxArcSegments)
        {
            float absSweep = Mathf.Abs(sweepRad);
            if (absSweep < 1e-4f) return 1;
            float rEff = Mathf.Max(radiusPx, 0f) + Mathf.Max(strokeHalfWidthPx, 0f);
            float maxStep = MaxSegmentAngleRad;
            if (rEff > maxErrorPx && maxErrorPx > 1e-4f)
            {
                float cosHalf = Mathf.Clamp(1f - maxErrorPx / rEff, -1f, 1f);
                float sagittaStep = 2f * Mathf.Acos(cosHalf);
                if (sagittaStep < maxStep) maxStep = sagittaStep;
            }
            int segs = Mathf.CeilToInt(absSweep / Mathf.Max(maxStep, 1e-4f));
            return Mathf.Clamp(segs, 2, Math.Max(2, maxSegments));
        }

        /// <summary>
        /// Samples a screen-space arc from <paramref name="sa"/> to <paramref name="sb"/> centered on
        /// <paramref name="sc"/> into <paramref name="dst"/> using adaptive sagitta-bounded tessellation.
        /// </summary>
        internal static int BuildArcPoints(Vector2 sa, Vector2 sb, Vector2 sc, float strokeHalfWidthPx,
            Vector2[] dst, int maxSegments = MaxArcSegments)
        {
            dst[0] = sa;
            Vector2 va = sa - sc;
            Vector2 vb = sb - sc;
            float ra = va.magnitude;
            float rb = vb.magnitude;
            if (ra < 1e-2f || rb < 1e-2f)
            {
                dst[1] = sb;
                return 2;
            }

            float angA = Mathf.Atan2(va.y, va.x);
            float angB = Mathf.Atan2(vb.y, vb.x);
            float delta = angB - angA;
            while (delta > Mathf.PI) delta -= Mathf.PI * 2f;
            while (delta < -Mathf.PI) delta += Mathf.PI * 2f;

            if (Mathf.Abs(delta) < 0.01f)
            {
                dst[1] = sb;
                return 2;
            }

            int cap = Math.Min(maxSegments, dst.Length - 1);
            int segs = ArcSegmentCount(Mathf.Max(ra, rb), delta, strokeHalfWidthPx, MaxChordErrorPx, cap);
            for (int k = 1; k < segs; k++)
            {
                float t = (float)k / segs;
                float ang = angA + delta * t;
                float r = Mathf.Lerp(ra, rb, t);
                dst[k] = new Vector2(sc.x + Mathf.Cos(ang) * r, sc.y + Mathf.Sin(ang) * r);
            }
            dst[segs] = sb;
            return segs + 1;
        }

        /// <summary>
        /// Computes mitered half-width normal offset vectors at every vertex of an open polyline or closed loop so
        /// adjacent segments share identical join endpoints with zero outer-corner gap and zero inner-corner overlap.
        /// </summary>
        internal static void ComputeStripMiterOffsets(Vector2[] pts, int ptCount, float halfWidth, bool closed,
            Vector2[] dstOffsets, Vector2[] tangentScratch)
        {
            int segCount = closed ? ptCount : ptCount - 1;
            Vector2 lastValid = new Vector2(1f, 0f);
            for (int k = 0; k < segCount; k++)
            {
                int next = closed ? (k + 1 == ptCount ? 0 : k + 1) : k + 1;
                Vector2 d = pts[next] - pts[k];
                float lenSq = d.sqrMagnitude;
                if (lenSq > 1e-10f)
                {
                    lastValid = d / Mathf.Sqrt(lenSq);
                    tangentScratch[k] = lastValid;
                }
                else
                {
                    tangentScratch[k] = lastValid;
                }
            }
            // Backfill any leading degenerate segment tangents with the first valid tangent found.
            for (int k = segCount - 2; k >= 0; k--)
            {
                int next = closed ? (k + 1 == ptCount ? 0 : k + 1) : k + 1;
                if ((pts[next] - pts[k]).sqrMagnitude <= 1e-10f)
                    tangentScratch[k] = tangentScratch[k + 1];
            }

            for (int k = 0; k < ptCount; k++)
            {
                if (!closed && k == 0)
                {
                    Vector2 t = tangentScratch[0];
                    dstOffsets[0] = new Vector2(-t.y * halfWidth, t.x * halfWidth);
                }
                else if (!closed && k == ptCount - 1)
                {
                    Vector2 t = tangentScratch[segCount - 1];
                    dstOffsets[k] = new Vector2(-t.y * halfWidth, t.x * halfWidth);
                }
                else
                {
                    int prevSeg = k == 0 ? segCount - 1 : k - 1;
                    int nextSeg = k;
                    Vector2 tIn = tangentScratch[prevSeg];
                    Vector2 tOut = tangentScratch[nextSeg];
                    Vector2 nIn = new Vector2(-tIn.y, tIn.x);
                    Vector2 nOut = new Vector2(-tOut.y, tOut.x);
                    Vector2 m = nIn + nOut;
                    float mLenSq = m.sqrMagnitude;
                    if (mLenSq < 1e-6f)
                    {
                        dstOffsets[k] = nOut * halfWidth;
                    }
                    else
                    {
                        m /= Mathf.Sqrt(mLenSq);
                        float cosHalf = Vector2.Dot(m, nOut);
                        float miterScale = Mathf.Min(1f / Mathf.Max(cosHalf, 1e-4f), MaxMiterRatio);
                        dstOffsets[k] = m * (halfWidth * miterScale);
                    }
                }
            }
        }

        /// <summary>
        /// Pure geometry builder for tests: emits the exact shared-vertex mitered strip positions and triangle indices
        /// of a link strip, as <see cref="PushCachedStrip"/> draws it (the miters of <see cref="ComputeStripMiterOffsets"/>).
        /// </summary>
        internal static void BuildStripGeometry(Vector2[] pts, int ptCount, float halfWidth, bool closed,
            Vector2[] dstVerts, ushort[] dstIndices, out int vertCount, out int indexCount)
        {
            vertCount = 0;
            indexCount = 0;
            if (ptCount < 2 || halfWidth <= 0f) return;
            var tangents = new Vector2[ptCount];
            var offsets = new Vector2[ptCount];
            ComputeStripMiterOffsets(pts, ptCount, halfWidth, closed, offsets, tangents);

            for (int k = 0; k < ptCount; k++)
            {
                dstVerts[vertCount++] = pts[k] - offsets[k];
                dstVerts[vertCount++] = pts[k] + offsets[k];
            }
            int segCount = closed ? ptCount : ptCount - 1;
            for (int k = 0; k < segCount; k++)
            {
                int next = closed ? (k + 1 == ptCount ? 0 : k + 1) : k + 1;
                ushort a0 = (ushort)(k * 2);
                ushort a1 = (ushort)(a0 + 1);
                ushort b0 = (ushort)(next * 2);
                ushort b1 = (ushort)(b0 + 1);
                dstIndices[indexCount++] = a0;
                dstIndices[indexCount++] = b0;
                dstIndices[indexCount++] = b1;
                dstIndices[indexCount++] = a0;
                dstIndices[indexCount++] = b1;
                dstIndices[indexCount++] = a1;
            }
        }

        internal void BeginLinkCacheFrame(SphereGridBoard board, float scale)
        {
            if (!ReferenceEquals(_linkCacheBoard, board)
                || _linkCacheGeomVer != board.GeometryVersion
                || Mathf.Abs(_linkCacheScale - scale) > 1e-4f)
            {
                _linkCacheBoard = board;
                _linkCacheGeomVer = board.GeometryVersion;
                _linkCacheScale = scale;
                _linkCacheEpoch++;
                if (_linkCacheEpoch == int.MaxValue)
                {
                    Array.Clear(_linkEpoch, 0, _linkEpoch.Length);
                    _linkCacheEpoch = 1;
                }
                _linkPoolUsed = 0;
            }
        }

        internal void ResolveLinkStrip(SphereGridBoard board, int linkIdx, float scale, float conservativeHalfW,
            out Vector2[] ptsBuf, out Vector2[] miterBuf, out int start, out int ptCount)
        {
            if ((uint)linkIdx < (uint)_linkEpoch.Length && _linkEpoch[linkIdx] == _linkCacheEpoch)
            {
                LastLinkCacheHits++;
                ptsBuf = _linkPtsPool;
                miterBuf = _linkMiterPool;
                start = _linkOffset[linkIdx];
                ptCount = _linkCount[linkIdx];
                return;
            }

            LastLinkCacheMisses++;
            var link = board.Links[linkIdx];
            var na = board.Nodes[link.A];
            var nb = board.Nodes[link.B];
            Vector2 saW = new Vector2(na.X * scale, na.Y * scale);
            Vector2 sbW = new Vector2(nb.X * scale, nb.Y * scale);

            if (!link.HasAnchor || link.Anchor >= board.NodeCount)
            {
                _arcPts[0] = saW;
                _arcPts[1] = sbW;
                ptCount = 2;
            }
            else
            {
                var anc = board.Nodes[link.Anchor];
                Vector2 scW = new Vector2(anc.X * scale, anc.Y * scale);
                ptCount = BuildArcPoints(saW, sbW, scW, conservativeHalfW, _arcPts, MaxArcSegments);
            }

            if (ptCount == 2)
            {
                Vector2 d = _arcPts[1] - _arcPts[0];
                float lenSq = d.sqrMagnitude;
                Vector2 n = lenSq > 1e-10f ? new Vector2(-d.y, d.x) / Mathf.Sqrt(lenSq) : new Vector2(0f, 1f);
                _stripOffsets[0] = n;
                _stripOffsets[1] = n;
            }
            else
            {
                ComputeStripMiterOffsets(_arcPts, ptCount, 1f, false, _stripOffsets, _stripTangents);
            }

            int needed = _linkPoolUsed + ptCount;
            if ((uint)linkIdx < (uint)_linkEpoch.Length && needed <= MaxLinkPoolCapacity)
            {
                if (needed > _linkPtsPool.Length)
                {
                    int nextCap = _linkPtsPool.Length;
                    while (nextCap < needed && nextCap < MaxLinkPoolCapacity) nextCap *= 2;
                    if (nextCap > MaxLinkPoolCapacity) nextCap = MaxLinkPoolCapacity;
                    Array.Resize(ref _linkPtsPool, nextCap);
                    Array.Resize(ref _linkMiterPool, nextCap);
                }
                start = _linkPoolUsed;
                Array.Copy(_arcPts, 0, _linkPtsPool, start, ptCount);
                Array.Copy(_stripOffsets, 0, _linkMiterPool, start, ptCount);
                _linkOffset[linkIdx] = start;
                _linkCount[linkIdx] = ptCount;
                _linkEpoch[linkIdx] = _linkCacheEpoch;
                _linkPoolUsed = needed;
                ptsBuf = _linkPtsPool;
                miterBuf = _linkMiterPool;
                return;
            }

            ptsBuf = _arcPts;
            miterBuf = _stripOffsets;
            start = 0;
        }

        private void PushCachedStrip(MeshGenerationContext context, Texture2D tex,
            Vector2[] ptsBuf, Vector2[] miterBuf, int start, int ptCount,
            Vector2 panOffset, float width, Rect uvCell, Color color)
        {
            if (ptCount < 2 || width <= 0f) return;
            float halfW = width * 0.5f;
            int segCount = ptCount - 1;
            EnsureCapacity(context, tex, ptCount * 2, segCount * 6);
            int baseV = _vertCount;
            Color32 tint = color;
            float uMid = uvCell.x + uvCell.width * 0.5f;
            var uv0 = new Vector2(uMid, uvCell.y);
            var uv1 = new Vector2(uMid, uvCell.y + uvCell.height);
            float px = panOffset.x;
            float py = panOffset.y;

            for (int k = 0; k < ptCount; k++)
            {
                Vector2 pt = ptsBuf[start + k];
                Vector2 m = miterBuf[start + k];
                float x = pt.x + px;
                float y = pt.y + py;
                float ox = m.x * halfW;
                float oy = m.y * halfW;
                _verts[_vertCount++] = new Vertex
                {
                    position = new Vector3(x - ox, y - oy, Vertex.nearZ),
                    uv = uv0,
                    tint = tint,
                };
                _verts[_vertCount++] = new Vertex
                {
                    position = new Vector3(x + ox, y + oy, Vertex.nearZ),
                    uv = uv1,
                    tint = tint,
                };
            }
            for (int k = 0; k < segCount; k++)
            {
                ushort a0 = (ushort)(baseV + k * 2);
                ushort a1 = (ushort)(a0 + 1);
                ushort b0 = (ushort)(a0 + 2);
                ushort b1 = (ushort)(a0 + 3);
                _indices[_indexCount++] = a0;
                _indices[_indexCount++] = b0;
                _indices[_indexCount++] = b1;
                _indices[_indexCount++] = a0;
                _indices[_indexCount++] = b1;
                _indices[_indexCount++] = a1;
            }
        }

        private void PushCachedDashedStrip(MeshGenerationContext context, Texture2D tex,
            Vector2[] ptsBuf, Vector2[] miterBuf, int start, int ptCount,
            Vector2 panOffset, float width, Rect uvCell, Color color, float uPhase, float dashPeriodPx)
        {
            if (ptCount < 2 || width <= 0f || dashPeriodPx <= 0.5f) return;
            float halfW = width * 0.5f;
            Color32 tint = color;
            float v0 = uvCell.y;
            float v1 = uvCell.y + uvCell.height;
            float uSafe0 = uvCell.x + uvCell.width * 0.08f;
            float uSafeSpan = uvCell.width * 0.84f;
            float invPeriod = 1f / dashPeriodPx;
            float accum = 0f;
            int segCount = ptCount - 1;

            for (int k = 0; k < segCount; k++)
            {
                Vector2 p0 = ptsBuf[start + k] + panOffset;
                Vector2 p1 = ptsBuf[start + k + 1] + panOffset;
                Vector2 dir = p1 - p0;
                float len = dir.magnitude;
                if (len < 1e-3f) continue;
                float invLen = 1f / len;
                Vector2 dirUnit = new Vector2(dir.x * invLen, dir.y * invLen);
                Vector2 offStart = miterBuf[start + k] * halfW;
                Vector2 offEnd = miterBuf[start + k + 1] * halfW;

                float segStart = 0f;
                int guard = 0;
                while (segStart < len - 1e-3f && guard < 64)
                {
                    guard++;
                    float ph0 = Mathf.Repeat((accum + segStart) * invPeriod + uPhase, 1f);
                    float remPhase = 1f - ph0;
                    if (remPhase < 1e-4f)
                    {
                        ph0 = 0f;
                        remPhase = 1f;
                    }
                    float stepLen = remPhase * dashPeriodPx;
                    float remaining = len - segStart;
                    float actualStep = stepLen < remaining ? stepLen : remaining;
                    float ph1 = ph0 + actualStep * invPeriod;
                    if (ph1 > 1f) ph1 = 1f;

                    float t0 = segStart * invLen;
                    float t1 = (segStart + actualStep) * invLen;
                    Vector2 q0 = p0 + dirUnit * segStart;
                    Vector2 q1 = p0 + dirUnit * (segStart + actualStep);
                    Vector2 o0 = Vector2.Lerp(offStart, offEnd, t0);
                    Vector2 o1 = Vector2.Lerp(offStart, offEnd, t1);
                    float u0 = uSafe0 + uSafeSpan * ph0;
                    float u1 = uSafe0 + uSafeSpan * ph1;

                    PushQuadVerts(context, tex,
                        MakeVert(q0 - o0, new Vector2(u0, v0), tint),
                        MakeVert(q1 - o1, new Vector2(u1, v0), tint),
                        MakeVert(q1 + o1, new Vector2(u1, v1), tint),
                        MakeVert(q0 + o0, new Vector2(u0, v1), tint));

                    segStart += actualStep;
                }
                accum += len;
            }
        }

        private void PushSprite(MeshGenerationContext context, Texture2D tex, Vector2 center, float radius,
            Rect uv, Color color)
        {
            Color32 tint = color;
            float x0 = center.x - radius, x1 = center.x + radius;
            float y0 = center.y - radius, y1 = center.y + radius;
            float u0 = uv.x, u1 = uv.x + uv.width;
            float v0 = uv.y, v1 = uv.y + uv.height;
            // UI Toolkit Y grows down while Texture2D V grows up, so top screen edge maps to v1.
            PushQuadVerts(context, tex,
                MakeVert(new Vector2(x0, y0), new Vector2(u0, v1), tint),
                MakeVert(new Vector2(x1, y0), new Vector2(u1, v1), tint),
                MakeVert(new Vector2(x1, y1), new Vector2(u1, v0), tint),
                MakeVert(new Vector2(x0, y1), new Vector2(u0, v0), tint));
        }

        private void PushGradientQuad(MeshGenerationContext context, Texture2D tex,
            Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
            Color32 c0, Color32 c1, Color32 c2, Color32 c3, Vector2 uv)
        {
            PushQuadVerts(context, tex,
                MakeVert(p0, uv, c0),
                MakeVert(p1, uv, c1),
                MakeVert(p2, uv, c2),
                MakeVert(p3, uv, c3));
        }

        private void PushQuadVerts(MeshGenerationContext context, Texture2D tex,
            Vertex v0, Vertex v1, Vertex v2, Vertex v3)
        {
            EnsureCapacity(context, tex, 4, 6);
            ushort b = (ushort)_vertCount;
            _verts[_vertCount++] = v0;
            _verts[_vertCount++] = v1;
            _verts[_vertCount++] = v2;
            _verts[_vertCount++] = v3;
            _indices[_indexCount++] = b;
            _indices[_indexCount++] = (ushort)(b + 1);
            _indices[_indexCount++] = (ushort)(b + 2);
            _indices[_indexCount++] = b;
            _indices[_indexCount++] = (ushort)(b + 2);
            _indices[_indexCount++] = (ushort)(b + 3);
        }

        private void EnsureCapacity(MeshGenerationContext context, Texture2D tex, int addVerts, int addIndices)
        {
            if (_vertCount + addVerts > MaxVertsPerChunk || _indexCount + addIndices > MaxIndicesPerChunk)
                Flush(context, tex);
        }

        private static Vertex MakeVert(Vector2 pos, Vector2 uv, Color32 tint)
        {
            return new Vertex
            {
                position = new Vector3(pos.x, pos.y, Vertex.nearZ),
                uv = uv,
                tint = tint,
            };
        }

        private void Flush(MeshGenerationContext context, Texture2D tex)
        {
            if (_vertCount <= 0 || _indexCount <= 0)
            {
                _vertCount = 0;
                _indexCount = 0;
                return;
            }
            LastVertexCount += _vertCount;
            LastIndexCount += _indexCount;
            LastFlushCount++;
            if (!_nativeVerts.IsCreated)
                _nativeVerts = new NativeArray<Vertex>(MaxVertsPerChunk, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (!_nativeIndices.IsCreated)
                _nativeIndices = new NativeArray<ushort>(MaxIndicesPerChunk, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            NativeArray<Vertex>.Copy(_verts, 0, _nativeVerts, 0, _vertCount);
            NativeArray<ushort>.Copy(_indices, 0, _nativeIndices, 0, _indexCount);
            MeshWriteData mesh = context.Allocate(_vertCount, _indexCount, tex);
            mesh.SetAllVertices(new NativeSlice<Vertex>(_nativeVerts, 0, _vertCount));
            mesh.SetAllIndices(new NativeSlice<ushort>(_nativeIndices, 0, _indexCount));
            _vertCount = 0;
            _indexCount = 0;
        }

        private static Vector2 MapPt(float x, float y, Vector2 center, float scale, Vector2 origin)
        {
            return new Vector2(origin.x + (x - center.x) * scale, origin.y + (y - center.y) * scale);
        }

        public void Dispose()
        {
            if (_nativeVerts.IsCreated) _nativeVerts.Dispose();
            if (_nativeIndices.IsCreated) _nativeIndices.Dispose();
            _vanilla.Dispose();
            _atlas.Dispose();
        }
    }
}
