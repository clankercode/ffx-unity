#nullable enable
using System;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>
    /// Lazy renderer for FFX's vanilla Sphere Grid deep-space cosmos background (<c>13568_19</c> space grid and
    /// <c>14336_19</c> counter-scrolling nebula/starlight, shared from <c>dat00</c> on both Standard and Expert).
    /// Cluster medallions are rendered procedurally so the unused 2.1 MB <c>10000_19</c> atlas is never fetched.
    /// Performs zero work and issues zero VBF texture requests while disabled; textures are requested only when
    /// <see cref="EnsureLoaded"/> is called while the vanilla background option is active and the Sphere Grid is open.
    /// <para>
    /// Ownership: <see cref="TextureFetcher.Request"/> returns raw decoded <see cref="TextureResult"/> RGBA bytes and
    /// does not create or cache <see cref="Texture2D"/> objects; this class owns the <see cref="Texture2D"/>s it
    /// uploads locally and destroys them in <see cref="Release"/> / <see cref="Dispose"/>.
    /// </para>
    /// </summary>
    internal sealed class SphereGridVanillaBackdrop : IDisposable
    {
        internal const int SlotSpaceGrid = 0;
        internal const int SlotNebula = 1;
        internal const int SlotSigil = 2;
        private const int SlotCount = 3;
        // Only SpaceGrid (0) and Nebula (1) are sampled by Draw(); never fetch/upload the unused 2.1 MB SlotSigil atlas.
        private const int ActiveFetchSlotCount = 2;

        internal const string SpaceGridPathStandard = "ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/13568_19.dds.phyre";
        internal const string NebulaPathStandard = "ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/14336_19.dds.phyre";
        internal const string SigilPathStandard = "ffx_data/gamedata/ps3data/menu/abmap/dat00/tex/d3d11/10000_19.dds.phyre";

        internal const string SpaceGridPathExpert = "ffx_data/gamedata/ps3data/menu/abmap/dat12/tex/d3d11/13568_19.dds.phyre";
        // 14336_19.dds.phyre only exists under dat00 in the VBF (dat12 only ships 13568_19 and 10000_19).
        internal const string NebulaPathExpert = NebulaPathStandard;
        internal const string SigilPathExpert = "ffx_data/gamedata/ps3data/menu/abmap/dat12/tex/d3d11/10000_19.dds.phyre";

        /// <summary>FFX <c>AbmapProjectGrid</c> tiles the space grid every 256 game coordinate units.</summary>
        internal const float SpaceGridTileUnits = 256f;
        internal const float NebulaTileUnits = 512f;
        internal const float NebulaParallax = 0.65f;
        /// <summary>Matches FFX's <c>AbmapGridMarkUVs</c> smooth counter-scroll cadence.</summary>
        internal const float NebulaScrollSpeed = 0.035f;

        private const int MaxFallbackLinesPerAxis = 24;
        private const int FallbackStarCount = 64;
        private const int MaxVisibleClusters = 160;
        private const int MaxMedallionVerts = 60000;

        private static readonly string[] StandardPaths = new string[]
        {
            SpaceGridPathStandard,
            NebulaPathStandard,
            SigilPathStandard,
        };

        private static readonly string[] ExpertPaths = new string[]
        {
            SpaceGridPathExpert,
            NebulaPathExpert,
            SigilPathExpert,
        };

        private static readonly string[] TextureNames = new string[]
        {
            "FFXU sphere grid space",
            "FFXU sphere grid nebula",
            "FFXU sphere grid sigils",
        };

        private static readonly Color32 BaseSpaceColor = new Color32(0x04, 0x07, 0x10, 0xFF);
        private static readonly Color32 SpaceGridTint = new Color32(180, 212, 245, 195);
        private static readonly Color32 NebulaCyanTint = new Color32(72, 168, 228, 76);
        private static readonly Color32 NebulaVioletTint = new Color32(118, 94, 224, 62);
        private static readonly Color32 FallbackGridMinor = new Color32(28, 56, 92, 54);
        private static readonly Color32 FallbackGridMajor = new Color32(48, 94, 144, 82);
        private static readonly Color32 ClusterRingOuterTint = new Color32(62, 134, 184, 44);
        private static readonly Color32 ClusterRingInnerTint = new Color32(96, 152, 212, 28);

        private static readonly StarSpec[] FallbackStars = BuildFallbackStars(FallbackStarCount);

        private readonly Texture2D?[] _textures = new Texture2D?[SlotCount];
        private readonly bool[] _ownsTextures = new bool[SlotCount];
        private readonly Task<TextureResult?>?[] _tasks = new Task<TextureResult?>?[SlotCount];
        private readonly bool[] _done = new bool[SlotCount];
        private int _requestedSet = -1;
        private bool _anyRequested;
        private bool _quittingHooked;

        private readonly struct StarSpec
        {
            internal readonly float X;
            internal readonly float Y;
            internal readonly float Size;
            internal readonly float Phase;
            internal readonly float Depth;
            internal readonly byte R;
            internal readonly byte G;
            internal readonly byte B;
            internal readonly byte BaseAlpha;

            internal StarSpec(float x, float y, float size, float phase, float depth, byte r, byte g, byte b, byte baseAlpha)
            {
                X = x;
                Y = y;
                Size = size;
                Phase = phase;
                Depth = depth;
                R = r;
                G = g;
                B = b;
                BaseAlpha = baseAlpha;
            }
        }

        internal bool HasRequested => _anyRequested;
        internal int RequestedSet => _requestedSet;
        internal bool SpaceGridReady => _textures[SlotSpaceGrid] != null;
        internal bool NebulaReady => _textures[SlotNebula] != null;
        internal bool SigilReady => _textures[SlotSigil] != null;
        internal Texture2D? SigilTexture => _textures[SlotSigil];

        internal static string PathFor(int texSet, int slot)
        {
            var table = texSet == 2 ? ExpertPaths : StandardPaths;
            return (uint)slot < (uint)table.Length ? table[slot] : table[0];
        }

        /// <summary>
        /// Lazily starts asynchronous VBF texture requests for the Standard (<c>dat00</c>) or Expert
        /// (<c>dat12</c>, <paramref name="texSet"/> == 2) abmap texture set. Safe no-op when
        /// <see cref="StateView3D"/> or <see cref="ClassicLibrary"/> is unavailable.
        /// </summary>
        internal void EnsureLoaded(int texSet)
        {
            int normalizedSet = texSet == 2 ? 2 : 0;
            if (_requestedSet >= 0 && _requestedSet != normalizedSet)
                Release();

            if (_textures[SlotSpaceGrid] != null && _textures[SlotNebula] != null)
            {
                _requestedSet = normalizedSet;
                return;
            }

            bool needAny = false;
            for (int i = 0; i < ActiveFetchSlotCount; i++)
            {
                if (_textures[i] == null && _tasks[i] == null && !_done[i])
                {
                    needAny = true;
                    break;
                }
            }
            if (!needAny) return;

            var world = StateView3D.Instance;
            if (world == null) return;
            var lib = world.Library;
            if (lib == null || !lib.Open) return;
            var fetch = lib.TextureRequests;
            if (fetch == null) return;

            _requestedSet = normalizedSet;
            var paths = normalizedSet == 2 ? ExpertPaths : StandardPaths;
            for (int i = 0; i < ActiveFetchSlotCount; i++)
            {
                if (_textures[i] != null || _tasks[i] != null || _done[i]) continue;
                _tasks[i] = fetch.Request("runtime", paths[i], 0);
                _anyRequested = true;
            }
        }

        /// <summary>
        /// Polls any in-flight VBF decode tasks and uploads newly ready textures on the main thread.
        /// Returns <c>true</c> on any call where at least one texture finished uploading.
        /// </summary>
        internal bool PollReady()
        {
            bool anyReady = false;
            for (int i = 0; i < ActiveFetchSlotCount; i++)
            {
                var task = _tasks[i];
                if (task == null || !task.IsCompleted) continue;
                _tasks[i] = null;
                var result = task.IsCompletedSuccessfully ? task.Result : null;
                if (result != null && result.width > 0 && result.height > 0
                    && result.Pixels != null && result.Pixels.LongLength == 4L * result.width * result.height)
                {
                    UploadTexture(result, i);
                    anyReady = true;
                }
                else
                {
                    _done[i] = true;
                }
            }
            return anyReady;
        }

        private void UploadTexture(TextureResult result, int slot)
        {
            FlipRows(result.Pixels, result.width, result.height);
            var tex = new Texture2D(result.width, result.height, TextureFormat.RGBA32, true, false)
            {
                name = TextureNames[slot],
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixelData(result.Pixels, 0);
            tex.Apply(true, true);
            _textures[slot] = tex;
            _ownsTextures[slot] = true;
            _done[slot] = true;
            if (!_quittingHooked)
            {
                _quittingHooked = true;
                Application.quitting += Release;
            }
        }

        private static void FlipRows(byte[] pixels, int width, int height)
        {
            int stride = width * 4;
            var row = new byte[stride];
            for (int y = 0; y < height / 2; y++)
            {
                int a = y * stride;
                int b = (height - 1 - y) * stride;
                Buffer.BlockCopy(pixels, a, row, 0, stride);
                Buffer.BlockCopy(pixels, b, pixels, a, stride);
                Buffer.BlockCopy(row, 0, pixels, b, stride);
            }
        }

        /// <summary>
        /// Draws the vanilla deep-space cosmos backdrop into <paramref name="context"/> with zero per-frame allocations
        /// and zero <see cref="Painter2D"/> calls.
        /// </summary>
        internal void Draw(MeshGenerationContext context, Rect area, Vector2 center, float scale, Vector2 origin,
            float animTime, Vector2[]? clusterPositions, ushort[]? clusterKinds, int clusterCount)
        {
            if (context == null || area.width <= 1f || area.height <= 1f) return;
            if (float.IsNaN(center.x) || float.IsNaN(center.y) || float.IsInfinity(center.x) || float.IsInfinity(center.y)) return;
            float safeScale = !float.IsNaN(scale) && !float.IsInfinity(scale) && scale > 0.001f ? scale : 1f;

            var spaceTex = _textures[SlotSpaceGrid];
            var nebulaTex = _textures[SlotNebula];

            if (spaceTex == null && nebulaTex == null)
            {
                // Single-mesh fallback: opaque base fill + world-aligned dark cosmic grid + subtle procedural stars.
                DrawProceduralFallback(context, area, center, safeScale, origin, animTime, drawBase: true, drawGrid: true, drawStars: true);
            }
            else
            {
                // 1. Opaque deep-space black-indigo base fill (#040710).
                DrawBaseFill(context, area);

                // 2. World-aligned repeating space grid (13568_19), or procedural grid while still decoding.
                if (spaceTex != null)
                    DrawSpaceGrid(context, area, center, safeScale, origin, spaceTex);
                else
                    DrawProceduralFallback(context, area, center, safeScale, origin, animTime, drawBase: false, drawGrid: true, drawStars: false);

                // 3. Two counter-scrolling nebula / starlight layers (14336_19), or procedural stars while still decoding.
                if (nebulaTex != null)
                    DrawNebulaLayers(context, area, center, safeScale, origin, animTime, nebulaTex);
                else
                    DrawProceduralFallback(context, area, center, safeScale, origin, animTime, drawBase: false, drawGrid: false, drawStars: true);
            }

            // 4. Subtle world-aligned geometric cluster sigil medallions behind clusters when provided.
            if (clusterCount > 0 && clusterPositions != null && clusterKinds != null)
                DrawClusterMedallions(context, area, center, safeScale, origin, clusterPositions, clusterKinds, clusterCount);
        }

        /// <summary>
        /// Computes repeating world-aligned space-grid UV bounds for <paramref name="area"/> so the grid tracks
        /// Sphere Grid panning and zooming 1:1.
        /// </summary>
        internal static void ComputeSpaceGridUvs(Rect area, Vector2 center, float scale, Vector2 origin,
            out float uLeft, out float uRight, out float vTop, out float vBottom)
        {
            float safeScale = scale > 0.001f ? scale : 1f;
            float invTile = 1f / SpaceGridTileUnits;
            uLeft = (center.x + (area.xMin - origin.x) / safeScale) * invTile;
            uRight = (center.x + (area.xMax - origin.x) / safeScale) * invTile;
            // Screen Y increases downward, uploaded Texture2D V increases upward.
            vTop = -(center.y + (area.yMin - origin.y) / safeScale) * invTile;
            vBottom = -(center.y + (area.yMax - origin.y) / safeScale) * invTile;
            float uShift = Mathf.Floor(uLeft);
            float vShift = Mathf.Floor(vBottom);
            uLeft -= uShift;
            uRight -= uShift;
            vTop -= vShift;
            vBottom -= vShift;
        }

        /// <summary>
        /// Computes the counter-scrolling UV phase offsets for the two nebula layers, matching FFX's
        /// <c>AbmapGridMarkUVs</c> dual strip drift (<c>+p, +p</c> and <c>1 - p, 1 - p + 0.5</c>).
        /// </summary>
        internal static void ComputeNebulaOffsets(float animTime, out float uA, out float vA, out float uB, out float vB)
        {
            float p = Mathf.Repeat(animTime * NebulaScrollSpeed, 1f);
            uA = p;
            vA = p;
            float r = 1f - p;
            uB = r;
            vB = r + 0.5f;
        }

        private static void DrawBaseFill(MeshGenerationContext context, Rect area)
        {
            var mesh = context.Allocate(4, 6);
            WriteQuad(mesh, 0, area.xMin, area.yMin, area.xMax, area.yMax, BaseSpaceColor);
        }

        private static void DrawSpaceGrid(MeshGenerationContext context, Rect area, Vector2 center, float scale,
            Vector2 origin, Texture2D tex)
        {
            ComputeSpaceGridUvs(area, center, scale, origin, out float uLeft, out float uRight, out float vTop, out float vBottom);
            var mesh = context.Allocate(4, 6, tex);
            WriteTexturedQuad(mesh, 0, area.xMin, area.yMin, area.xMax, area.yMax, uLeft, vTop, uRight, vBottom, SpaceGridTint);
        }

        private static void DrawNebulaLayers(MeshGenerationContext context, Rect area, Vector2 center, float scale,
            Vector2 origin, float animTime, Texture2D tex)
        {
            float inv = 1f / NebulaTileUnits;
            float cx = center.x * NebulaParallax;
            float cy = center.y * NebulaParallax;
            float u0 = (cx + (area.xMin - origin.x) / scale) * inv;
            float u1 = (cx + (area.xMax - origin.x) / scale) * inv;
            float v0 = -(cy + (area.yMin - origin.y) / scale) * inv;
            float v1 = -(cy + (area.yMax - origin.y) / scale) * inv;
            float uShift = Mathf.Floor(u0);
            float vShift = Mathf.Floor(v1);
            u0 -= uShift;
            u1 -= uShift;
            v0 -= vShift;
            v1 -= vShift;

            ComputeNebulaOffsets(animTime, out float uA, out float vA, out float uB, out float vB);

            var mesh = context.Allocate(8, 12, tex);
            WriteTexturedQuad(mesh, 0, area.xMin, area.yMin, area.xMax, area.yMax,
                u0 + uA, v0 + vA, u1 + uA, v1 + vA, NebulaCyanTint);
            WriteTexturedQuad(mesh, 4, area.xMin, area.yMin, area.xMax, area.yMax,
                u0 + uB, v0 + vB, u1 + uB, v1 + vB, NebulaVioletTint);
        }

        private static void DrawProceduralFallback(MeshGenerationContext context, Rect area, Vector2 center, float scale,
            Vector2 origin, float animTime, bool drawBase, bool drawGrid, bool drawStars)
        {
            int vLines = 0;
            int hLines = 0;
            float step = SpaceGridTileUnits * 0.5f;
            float firstX = 0f;
            float firstY = 0f;
            float worldLeft = 0f;
            float worldTop = 0f;

            if (drawGrid)
            {
                worldLeft = center.x + (area.xMin - origin.x) / scale;
                float worldRight = center.x + (area.xMax - origin.x) / scale;
                worldTop = center.y + (area.yMin - origin.y) / scale;
                float worldBottom = center.y + (area.yMax - origin.y) / scale;

                float spanX = Mathf.Max(1f, worldRight - worldLeft);
                float spanY = Mathf.Max(1f, worldBottom - worldTop);
                float maxSpan = Mathf.Max(spanX, spanY);
                while (maxSpan / step > MaxFallbackLinesPerAxis - 2)
                    step *= 2f;

                firstX = Mathf.Ceil(worldLeft / step) * step;
                firstY = Mathf.Ceil(worldTop / step) * step;
                for (float wx = firstX; wx <= worldRight && vLines < MaxFallbackLinesPerAxis; wx += step)
                    vLines++;
                for (float wy = firstY; wy <= worldBottom && hLines < MaxFallbackLinesPerAxis; wy += step)
                    hLines++;
            }

            int totalQuads = (drawBase ? 1 : 0) + vLines + hLines + (drawStars ? FallbackStars.Length : 0);
            if (totalQuads <= 0) return;

            var mesh = context.Allocate(totalQuads * 4, totalQuads * 6);
            int baseV = 0;

            if (drawBase)
            {
                WriteQuad(mesh, baseV, area.xMin, area.yMin, area.xMax, area.yMax, BaseSpaceColor);
                baseV += 4;
            }

            if (drawGrid)
            {
                float majorStep = step * 2f;
                for (int i = 0; i < vLines; i++)
                {
                    float wx = firstX + i * step;
                    float sx = origin.x + (wx - center.x) * scale;
                    bool major = Mathf.Abs(Mathf.Repeat(wx + majorStep * 0.5f, majorStep) - majorStep * 0.5f) < step * 0.1f;
                    float hw = major ? 0.75f : 0.5f;
                    WriteQuad(mesh, baseV, sx - hw, area.yMin, sx + hw, area.yMax, major ? FallbackGridMajor : FallbackGridMinor);
                    baseV += 4;
                }
                for (int i = 0; i < hLines; i++)
                {
                    float wy = firstY + i * step;
                    float sy = origin.y + (wy - center.y) * scale;
                    bool major = Mathf.Abs(Mathf.Repeat(wy + majorStep * 0.5f, majorStep) - majorStep * 0.5f) < step * 0.1f;
                    float hh = major ? 0.75f : 0.5f;
                    WriteQuad(mesh, baseV, area.xMin, sy - hh, area.xMax, sy + hh, major ? FallbackGridMajor : FallbackGridMinor);
                    baseV += 4;
                }
            }

            if (drawStars)
            {
                float w = area.width;
                float h = area.height;
                for (int i = 0; i < FallbackStars.Length; i++)
                {
                    var st = FallbackStars[i];
                    float parallax = st.Depth * 0.00018f;
                    float driftX = animTime * 0.0045f * st.Depth;
                    float driftY = animTime * 0.0022f * st.Depth;
                    float nx = Mathf.Repeat(st.X - center.x * parallax + driftX, 1f);
                    float ny = Mathf.Repeat(st.Y - center.y * parallax + driftY, 1f);
                    float sx = area.xMin + nx * w;
                    float sy = area.yMin + ny * h;
                    float twinkle = 0.68f + 0.32f * Mathf.Sin(animTime * (1.2f + st.Depth * 0.7f) + st.Phase);
                    byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(st.BaseAlpha * twinkle), 12, 235);
                    float half = st.Size * 0.5f;
                    WriteQuad(mesh, baseV, sx - half, sy - half, sx + half, sy + half, new Color32(st.R, st.G, st.B, alpha));
                    baseV += 4;
                }
            }
        }

        private static void DrawClusterMedallions(MeshGenerationContext context, Rect area, Vector2 center, float scale,
            Vector2 origin, Vector2[] positions, ushort[] kinds, int count)
        {
            int n = Math.Min(count, Math.Min(positions.Length, kinds.Length));
            float stroke = Mathf.Clamp(1.25f * Mathf.Sqrt(scale), 0.9f, 2.0f);
            int totalVerts = 0;
            int totalIndices = 0;
            int visible = 0;
            for (int i = 0; i < n && visible < MaxVisibleClusters; i++)
            {
                float rScreen = ClusterRadiusUnits(kinds[i]) * scale;
                if (rScreen < 6f) continue;
                float sx = origin.x + (positions[i].x - center.x) * scale;
                float sy = origin.y + (positions[i].y - center.y) * scale;
                if (sx + rScreen < area.xMin || sx - rScreen > area.xMax
                    || sy + rScreen < area.yMin || sy - rScreen > area.yMax)
                    continue;
                int segOut = SphereGridCanvas.ArcSegmentCount(rScreen, Mathf.PI * 2f, stroke * 0.5f,
                    SphereGridCanvas.MaxChordErrorPx, SphereGridCanvas.MaxRingSegments);
                float innerR = rScreen * 0.72f;
                int segIn = SphereGridCanvas.ArcSegmentCount(innerR, Mathf.PI * 2f, stroke * 0.375f,
                    SphereGridCanvas.MaxChordErrorPx, SphereGridCanvas.MaxRingSegments);
                int needVerts = (segOut + segIn) * 2;
                if (totalVerts + needVerts > MaxMedallionVerts) break;
                totalVerts += needVerts;
                totalIndices += (segOut + segIn) * 6;
                visible++;
            }
            if (visible == 0) return;

            var mesh = context.Allocate(totalVerts, totalIndices);
            int baseV = 0;
            int drawn = 0;

            for (int i = 0; i < n && drawn < visible; i++)
            {
                float rScreen = ClusterRadiusUnits(kinds[i]) * scale;
                if (rScreen < 6f) continue;
                float sx = origin.x + (positions[i].x - center.x) * scale;
                float sy = origin.y + (positions[i].y - center.y) * scale;
                if (sx + rScreen < area.xMin || sx - rScreen > area.xMax
                    || sy + rScreen < area.yMin || sy - rScreen > area.yMax)
                    continue;

                int segOut = SphereGridCanvas.ArcSegmentCount(rScreen, Mathf.PI * 2f, stroke * 0.5f,
                    SphereGridCanvas.MaxChordErrorPx, SphereGridCanvas.MaxRingSegments);
                WriteRing(mesh, baseV, sx, sy, rScreen, Mathf.Max(1f, rScreen - stroke), segOut, ClusterRingOuterTint);
                baseV += segOut * 2;

                float innerR = rScreen * 0.72f;
                int segIn = SphereGridCanvas.ArcSegmentCount(innerR, Mathf.PI * 2f, stroke * 0.375f,
                    SphereGridCanvas.MaxChordErrorPx, SphereGridCanvas.MaxRingSegments);
                WriteRing(mesh, baseV, sx, sy, innerR, Mathf.Max(0.5f, innerR - stroke * 0.75f), segIn, ClusterRingInnerTint);
                baseV += segIn * 2;
                drawn++;
            }
        }

        private static float ClusterRadiusUnits(ushort kind)
        {
            switch (kind & 7)
            {
                case 0: return 56f;
                case 1: return 74f;
                case 2: return 92f;
                case 3: return 110f;
                case 4: return 126f;
                default: return 86f;
            }
        }

        private static void WriteQuad(MeshWriteData mesh, int baseVertex, float x0, float y0, float x1, float y1, Color32 tint)
        {
            mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = tint });
            mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = tint });
            mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = tint });
            mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = tint });
            ushort v0 = (ushort)baseVertex;
            ushort v1 = (ushort)(baseVertex + 1);
            ushort v2 = (ushort)(baseVertex + 2);
            ushort v3 = (ushort)(baseVertex + 3);
            mesh.SetNextIndex(v0); mesh.SetNextIndex(v1); mesh.SetNextIndex(v2);
            mesh.SetNextIndex(v0); mesh.SetNextIndex(v2); mesh.SetNextIndex(v3);
        }

        private static void WriteTexturedQuad(MeshWriteData mesh, int baseVertex, float x0, float y0, float x1, float y1,
            float u0, float v0, float u1, float v1, Color32 tint)
        {
            mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = tint, uv = new Vector2(u0, v0) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = tint, uv = new Vector2(u1, v0) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = tint, uv = new Vector2(u1, v1) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = tint, uv = new Vector2(u0, v1) });
            ushort i0 = (ushort)baseVertex;
            ushort i1 = (ushort)(baseVertex + 1);
            ushort i2 = (ushort)(baseVertex + 2);
            ushort i3 = (ushort)(baseVertex + 3);
            mesh.SetNextIndex(i0); mesh.SetNextIndex(i1); mesh.SetNextIndex(i2);
            mesh.SetNextIndex(i0); mesh.SetNextIndex(i2); mesh.SetNextIndex(i3);
        }

        private static void WriteRing(MeshWriteData mesh, int baseVertex, float cx, float cy, float rOuter, float rInner,
            int segments, Color32 tint)
        {
            float step = Mathf.PI * 2f / segments;
            for (int k = 0; k < segments; k++)
            {
                float a = k * step;
                float ux = Mathf.Cos(a);
                float uy = Mathf.Sin(a);
                mesh.SetNextVertex(new Vertex
                {
                    position = new Vector3(cx + ux * rOuter, cy + uy * rOuter, Vertex.nearZ),
                    tint = tint,
                });
            }
            for (int k = 0; k < segments; k++)
            {
                float a = k * step;
                float ux = Mathf.Cos(a);
                float uy = Mathf.Sin(a);
                mesh.SetNextVertex(new Vertex
                {
                    position = new Vector3(cx + ux * rInner, cy + uy * rInner, Vertex.nearZ),
                    tint = tint,
                });
            }
            for (int k = 0; k < segments; k++)
            {
                int k1 = k + 1 < segments ? k + 1 : 0;
                ushort o0 = (ushort)(baseVertex + k);
                ushort o1 = (ushort)(baseVertex + k1);
                ushort i0 = (ushort)(baseVertex + segments + k);
                ushort i1 = (ushort)(baseVertex + segments + k1);
                mesh.SetNextIndex(o0); mesh.SetNextIndex(o1); mesh.SetNextIndex(i1);
                mesh.SetNextIndex(o0); mesh.SetNextIndex(i1); mesh.SetNextIndex(i0);
            }
        }

        private static StarSpec[] BuildFallbackStars(int count)
        {
            var stars = new StarSpec[count];
            uint state = 0x51A7E29Du;
            for (int i = 0; i < count; i++)
            {
                float x = NextUnit(ref state);
                float y = NextUnit(ref state);
                float depth = 0.35f + 0.95f * NextUnit(ref state);
                float size = 1.25f + 1.4f * NextUnit(ref state);
                float phase = NextUnit(ref state) * Mathf.PI * 2f;
                int tintPick = (int)(NextU32(ref state) % 3u);
                byte r, g, b;
                if (tintPick == 0) { r = 175; g = 225; b = 255; }      // cool cyan-white
                else if (tintPick == 1) { r = 210; g = 222; b = 255; } // crisp starlight
                else { r = 185; g = 178; b = 248; }                    // pale violet
                byte alpha = (byte)(72 + (int)(110f * NextUnit(ref state)));
                stars[i] = new StarSpec(x, y, size, phase, depth, r, g, b, alpha);
            }
            return stars;
        }

        private static uint NextU32(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        private static float NextUnit(ref uint state) => (NextU32(ref state) & 0x00FFFFFFu) * (1f / 16777216f);

        /// <summary>EditMode tests: binds external textures without taking ownership (never destroyed by <see cref="Release"/>).</summary>
        internal void SetTexturesForTest(Texture2D? spaceGrid, Texture2D? nebula, Texture2D? sigil)
        {
            Release();
            _textures[SlotSpaceGrid] = spaceGrid;
            _textures[SlotNebula] = nebula;
            _textures[SlotSigil] = sigil;
            _ownsTextures[SlotSpaceGrid] = false;
            _ownsTextures[SlotNebula] = false;
            _ownsTextures[SlotSigil] = false;
            _done[SlotSpaceGrid] = spaceGrid != null;
            _done[SlotNebula] = nebula != null;
            _done[SlotSigil] = sigil != null;
        }

        /// <summary>Releases any textures owned by this renderer and clears pending decode state.</summary>
        internal void Release()
        {
            if (_quittingHooked)
            {
                _quittingHooked = false;
                Application.quitting -= Release;
            }
            for (int i = 0; i < SlotCount; i++)
            {
                var tex = _textures[i];
                if (tex != null && _ownsTextures[i])
                {
                    if (Application.isPlaying) Object.Destroy(tex);
                    else Object.DestroyImmediate(tex);
                }
                _textures[i] = null;
                _ownsTextures[i] = false;
                _tasks[i] = null;
                _done[i] = false;
            }
            _requestedSet = -1;
            _anyRequested = false;
        }

        public void Dispose() => Release();
    }
}
