#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// Lane B371 (map-fog): pure cell transform, mask builders (Classic 64x64 crisp and Remastered 128x128 soft),
    /// marker visibility rule, and walkable revealed-share math for the game's guide fog of war
    /// (<c>Guide_RevealFog</c> <c>0x0091f420</c>, <c>rcbgGuideSetWalkFog</c> <c>0x0091ce50</c>).
    /// </summary>
    public static class MapFog
    {
        public const int GridSize = 64;
        public const int TotalCells = GridSize * GridSize;
        public const int BitmapBytes = TotalCells / 8;
        /// <summary>Lane B501 review: a fog wall fragment is dropped where its ground is at least this visible (the
        /// reveal's half-way point: Classic is a hard 0/1 step there, Remastered's soft edge crosses it once), and
        /// the census counts a burial by the same number. HLSL twin: MAP_FOG_WALL_CLEAR in MapCommon.hlsl.</summary>
        public const float WallClearVisibility = .5f;
        public const float DefaultCellSize = 40f;
        /// <summary>Lane B539 (map-fog-angles): depth of the ground mist over the nearest walkable floor, world units.
        /// HLSL twin: MAP_FOG_MIST_HEIGHT in MapCommon.hlsl.</summary>
        public const float MistHeight = 34f;
        /// <summary>Lane B539: the ground mist's extinction per world unit of unexplored path. HLSL twin: MAP_FOG_MIST_DENSITY.</summary>
        public const float MistDensity = .028f;
        /// <summary>Lane B539: the least mist an unexplored surface carries, whatever its height. HLSL twin: MAP_FOG_MIST_FLOOR.</summary>
        public const float MistFloor = .30f;
        /// <summary>Lane B539 review: the most of the mist that may lie over fully explored ground (a curtain of
        /// unexplored mist in front of it), so explored ground always keeps over half its presence.
        /// HLSL twin: MAP_FOG_MIST_REVEALED_CAP.</summary>
        public const float MistRevealedCap = .80f;
        /// <summary>Lane B539: the shallowest sight line the mist path uses (sine of the elevation), so a grazing view's
        /// path stays finite. HLSL twin: the .14 in MapFogMist.</summary>
        public const float MistMinSine = .14f;

        /// <summary>
        /// Lane B539: how much ink (silhouette lines) an unexplored surface keeps, by its visibility: .30 at 0, 1 when
        /// revealed. Below the reveal's half-way point it stays under .5, which is what lets the census tell a fogged
        /// shape (drawn on purpose, faint) from shown detail. HLSL twin: MapFogShapePresence.
        /// </summary>
        public static float ShapePresence(float fogVis)
        {
            float v = Mathf.Clamp01(fogVis);
            return Mathf.Lerp(.30f, 1f, v * v);
        }

        /// <summary>
        /// Lane B539: the ground mist in front of a surface point (0 clear, 1 thick), the C# twin of MapFogMist without
        /// the drift noise (drift = 1). <paramref name="hiddenAlongRay"/> is the unexplored share (1 - visibility) of the
        /// ground the sight line crosses inside the mist layer; <paramref name="heightAboveFloor"/> is the point's height
        /// over its nearest walkable floor; <paramref name="sinElevation"/> the sight line's |sine| toward the eye.
        /// The mist comes only from unexplored ground along the ray (and the floor on unexplored surfaces), so a revealed
        /// point seen across revealed ground is never misted: nothing is drawn over explored space.
        /// </summary>
        public static float Mist(float hiddenAlongRay, float heightAboveFloor, float sinElevation, float fogVis)
        {
            float sinE = Mathf.Max(Mathf.Abs(sinElevation), MistMinSine);
            float rise = Mathf.Clamp(MistHeight - Mathf.Max(heightAboveFloor, 0f), 0f, MistHeight);
            float path = rise / sinE;
            float mist = 1f - Mathf.Exp(-MistDensity * path * Mathf.Clamp01(hiddenAlongRay));
            mist *= Mathf.Lerp(1f, MistRevealedCap, Mathf.Clamp01(fogVis));
            return Mathf.Clamp01(Mathf.Max(mist, MistFloor * (1f - Mathf.Clamp01(fogVis))));
        }

        /// <summary>Lane B539: the ink presence a surface writes to the aux target (the census reads it).
        /// HLSL twin: the aux w in MapSurface/MapSlab, (1 - fade) · ShapePresence(fogVis) · (1 - .55 · mist) ·
        /// VeilInk(veil) (lane B593; veil 0 gives B539's presence).</summary>
        public static float SurfacePresence(float fade, float fogVis, float mist, float veil = 0f)
            => (1f - Mathf.Clamp01(fade)) * ShapePresence(fogVis) * (1f - .55f * Mathf.Clamp01(mist)) * VeilInk(veil);
        /// <summary>Lane B593 (map-fog-strength): the most of the veil's haze an unexplored surface takes at full
        /// strength. HLSL twin: MAP_FOG_VEIL_MAX in MapCommon.hlsl.</summary>
        public const float VeilMax = .94f;
        /// <summary>Lane B593: the ink (silhouette lines) an unexplored surface keeps under the full veil.
        /// HLSL twin: MAP_FOG_VEIL_INK.</summary>
        public const float VeilInkFloor = .20f;

        /// <summary>
        /// Lane B593: how much of the veil's haze covers a surface (0..VeilMax). B539's look kept every unexplored
        /// corridor readable from above (the relief is lit by its normal, the ink draws its edges, the ground mist is
        /// thickest and palest on the floor); the veil lays one haze over all three whose tone depends only on the
        /// world xz. It is gone by the reveal's half-way point, so explored ground and the frontier band never carry
        /// it. HLSL twin: MapFogVeil.
        /// </summary>
        public static float Veil(float strength, float fogVis) => Mathf.Clamp01(strength) * VeilMax * (1f - HlslSmooth(0f, .5f, fogVis));

        /// <summary>Lane B593: the ink an unexplored surface keeps under <paramref name="veil"/>. HLSL twin: MapFogVeilInk.</summary>
        public static float VeilInk(float veil) => 1f - (1f - VeilInkFloor) * Mathf.Clamp01(veil);

        /// <summary>HLSL's smoothstep (Mathf.SmoothStep interpolates between two values instead).</summary>
        internal static float HlslSmooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Resolution of the smoothed Remastered fog mask texture (2x the 64x64 native grid).</summary>
        public const int SmoothSize = 128;

        // Separable 5-tap Gaussian weights (sigma = 1.0 texel per pass; 3 passes -> sigma ~ 1.73 texels = 0.87 cells).
        private static readonly float[] BlurWeights = { 0.06136f, 0.24477f, 0.38774f, 0.24477f, 0.06136f };

        /// <summary>
        /// Converts a field/Unity world-space XZ point (X and Z match FFX field space; Y is inverted) to the native
        /// 64x64 fog cell, matching <c>Guide_RevealFog</c> (<c>0x0091f420</c>):
        /// <c>ix = trunc((x - originX) / cellSize)</c>, <c>iz = trunc((originZ - z) / cellSize)</c>, clamped to 0..63.
        /// </summary>
        public static (int Cx, int Cz) WorldToCell(float worldX, float worldZ, float originX, float originZ, float cellSize = DefaultCellSize)
        {
            if (cellSize <= 0f || !float.IsFinite(worldX) || !float.IsFinite(worldZ) || !float.IsFinite(originX) || !float.IsFinite(originZ))
                return (0, 0);
            double fx = ((double)worldX - originX) / cellSize;
            double fz = ((double)originZ - worldZ) / cellSize;
            int cx = fx < 0.0 ? 0 : fx >= GridSize ? GridSize - 1 : (int)fx;
            int cz = fz < 0.0 ? 0 : fz >= GridSize ? GridSize - 1 : (int)fz;
            return (cx, cz);
        }

        /// <summary>Whether cell (<paramref name="cx"/>, <paramref name="cz"/>) is marked revealed in the 512-byte bitmap.</summary>
        public static bool IsCellRevealed(byte[]? bitmap, int cx, int cz)
        {
            if (bitmap == null || bitmap.Length < BitmapBytes || (uint)cx >= GridSize || (uint)cz >= GridSize)
                return false;
            int bit = cz * GridSize + cx;
            return (bitmap[bit >> 3] & (1 << (bit & 7))) != 0;
        }

        /// <summary>Whether the world-space point (<paramref name="worldX"/>, <paramref name="worldZ"/>) lies in a revealed cell.</summary>
        public static bool IsWorldRevealed(byte[]? bitmap, float worldX, float worldZ, float originX, float originZ, float cellSize = DefaultCellSize)
        {
            if (bitmap == null || bitmap.Length < BitmapBytes || cellSize <= 0f) return false;
            var (cx, cz) = WorldToCell(worldX, worldZ, originX, originZ, cellSize);
            return IsCellRevealed(bitmap, cx, cz);
        }

        /// <summary>
        /// Markers always drawn over fog of war: the player's own spot (always shown), the story objective arrow
        /// (<c>Destination</c>, drawn unmasked by <c>rcbgGuideDrawPlayer</c> in the game), party members, and pings.
        /// Discovery markers (chests, primers, exits, one-way arrows, NPCs, creatures, save spheres) stay hidden in
        /// unrevealed cells until walked near.
        /// </summary>
        public static bool AlwaysVisibleMarker(MarkerKind kind) =>
            kind == MarkerKind.Player || kind == MarkerKind.Destination || kind == MarkerKind.Party || kind == MarkerKind.Ping;

        /// <summary>Whether <paramref name="kind"/> at <paramref name="worldPos"/> should be drawn under the current fog state.</summary>
        public static bool ShowsMarker(bool fogActive, byte[]? bitmap, float originX, float originZ, float cellSize, MarkerKind kind, Vector3 worldPos)
        {
            if (!fogActive || AlwaysVisibleMarker(kind)) return true;
            return IsWorldRevealed(bitmap, worldPos.x, worldPos.z, originX, originZ, cellSize);
        }

        /// <summary>Lane B602: whether the fog never hides <paramref name="marker"/>: its kind (<see cref="AlwaysVisibleMarker"/>), or
        /// its mod asked for it (<see cref="MapMarker.OverFog"/>).</summary>
        public static bool AlwaysVisible(in MapMarker marker) => marker.OverFog || AlwaysVisibleMarker(marker.Icon);

        /// <summary>Whether <paramref name="marker"/> is drawn under the current fog state.</summary>
        public static bool ShowsMarker(bool fogActive, byte[]? bitmap, float originX, float originZ, float cellSize, in MapMarker marker) =>
            marker.OverFog || ShowsMarker(fogActive, bitmap, originX, originZ, cellSize, marker.Icon, marker.Position);

        /// <summary>
        /// Whether the fog mask pass should run: only when the room's guide keeps fog (<paramref name="roomHasFog"/>)
        /// AND the player's "Minimap: fog of war" setting is on (<paramref name="settingEnabled"/>).
        /// </summary>
        public static bool ShouldMask(bool roomHasFog, bool settingEnabled) => roomHasFog && settingEnabled;

        /// <summary>
        /// Packs the 64x64 fog bitmap into a 64x64 single-channel byte mask (0 = unrevealed, 255 = revealed) for
        /// Classic look (point-filtered crisp 40-unit cells). Allocates nothing.
        /// </summary>
        public static void BuildClassicMask(byte[] bitmap, byte[] dst64)
        {
            if (bitmap == null || bitmap.Length < BitmapBytes || dst64 == null || dst64.Length < TotalCells) return;
            for (int cz = 0; cz < GridSize; cz++)
            {
                int rowByte = cz * 8;
                int rowDst = cz * GridSize;
                for (int b = 0; b < 8; b++)
                {
                    byte bits = bitmap[rowByte + b];
                    int col = rowDst + (b << 3);
                    for (int k = 0; k < 8; k++)
                        dst64[col + k] = (bits & (1 << k)) != 0 ? (byte)255 : (byte)0;
                }
            }
        }

        /// <summary>
        /// Builds a softly blurred 128x128 single-channel byte mask from the 64x64 fog bitmap for Remastered look:
        /// 2x upsample followed by 3 separable 5-tap Gaussian passes so 40-unit squares melt into smooth organic edges
        /// while keeping the player's revealed radius-2 diamond clear at its centre. Allocates nothing.
        /// </summary>
        public static void BuildSmoothMask(byte[] bitmap, byte[] dst128, float[] scratchA, float[] scratchB)
        {
            const int total = SmoothSize * SmoothSize;
            if (bitmap == null || bitmap.Length < BitmapBytes || dst128 == null || dst128.Length < total
                || scratchA == null || scratchA.Length < total || scratchB == null || scratchB.Length < total)
                return;

            BuildSmoothMaskFloat(bitmap, scratchA, scratchB);

            // Quantize to R8.
            for (int i = 0; i < total; i++)
            {
                int b = Mathf.RoundToInt(Mathf.Clamp01(scratchA[i]) * 255f);
                dst128[i] = (byte)b;
            }
        }

        /// <summary>
        /// Computes the unquantized 128x128 blurred Remastered fog mask into <paramref name="dst128"/> (values in 0..1),
        /// using <paramref name="scratch128"/> as the separable blur scratch buffer. Allocates nothing.
        /// </summary>
        public static void BuildSmoothMaskFloat(byte[] bitmap, float[] dst128, float[] scratch128)
        {
            const int n = SmoothSize;
            const int total = n * n;
            if (bitmap == null || bitmap.Length < BitmapBytes || dst128 == null || dst128.Length < total
                || scratch128 == null || scratch128.Length < total)
                return;

            // 1. 2x nearest upsample of the 64x64 binary bitmap into 128x128 dst128.
            for (int cz = 0; cz < GridSize; cz++)
            {
                int rowByte = cz * 8;
                int y0 = (cz * 2) * n;
                int y1 = y0 + n;
                for (int b = 0; b < 8; b++)
                {
                    byte bits = bitmap[rowByte + b];
                    int xBase = b * 16;
                    for (int k = 0; k < 8; k++)
                    {
                        float v = (bits & (1 << k)) != 0 ? 1f : 0f;
                        int x0 = xBase + k * 2;
                        dst128[y0 + x0] = v;
                        dst128[y0 + x0 + 1] = v;
                        dst128[y1 + x0] = v;
                        dst128[y1 + x0 + 1] = v;
                    }
                }
            }

            // 2. Three separable 5-tap Gaussian blur passes (zero-padded outside grid so edges fade cleanly).
            BlurPassesSubRect(dst128, scratch128, 0, n - 1, 0, n - 1);
        }

        /// <summary>
        /// Runs the three separable 5-tap Gaussian blur passes over the sub-rectangle affected by cells in
        /// [<paramref name="ax0"/>..<paramref name="ax1"/>] × [<paramref name="ay0"/>..<paramref name="ay1"/>]
        /// (128x128 texel coordinates). Expects <paramref name="dst128"/> to be populated over that box padded by
        /// 12 texels (clamped to 0..127); produces bit-for-bit identical output to a full-grid blur over the box
        /// padded by 6 texels. Allocates nothing.
        /// </summary>
        internal static void BlurPassesSubRect(float[] dst128, float[] scratch128, int ax0, int ax1, int ay0, int ay1)
        {
            const int n = SmoothSize;
            float w0 = BlurWeights[0], w1 = BlurWeights[1], w2 = BlurWeights[2], w3 = BlurWeights[3], w4 = BlurWeights[4];
            for (int pass = 0; pass < 3; pass++)
            {
                int m = 10 - pass * 2; // 10, 8, 6
                int hx0 = ax0 - m; if (hx0 < 0) hx0 = 0;
                int hx1 = ax1 + m; if (hx1 >= n) hx1 = n - 1;
                int hy0 = ay0 - (m + 2); if (hy0 < 0) hy0 = 0;
                int hy1 = ay1 + (m + 2); if (hy1 >= n) hy1 = n - 1;

                // Horizontal: dst128 -> scratch128
                for (int y = hy0; y <= hy1; y++)
                {
                    int row = y * n;
                    for (int x = hx0; x <= hx1; x++)
                    {
                        float s = dst128[row + x] * w2;
                        if (x >= 2) s += dst128[row + x - 2] * w0;
                        if (x >= 1) s += dst128[row + x - 1] * w1;
                        if (x + 1 < n) s += dst128[row + x + 1] * w3;
                        if (x + 2 < n) s += dst128[row + x + 2] * w4;
                        scratch128[row + x] = s;
                    }
                }

                int vy0 = ay0 - m; if (vy0 < 0) vy0 = 0;
                int vy1 = ay1 + m; if (vy1 >= n) vy1 = n - 1;

                // Vertical: scratch128 -> dst128
                for (int y = vy0; y <= vy1; y++)
                {
                    int row = y * n;
                    int ym2 = y >= 2 ? (y - 2) * n : -1;
                    int ym1 = y >= 1 ? (y - 1) * n : -1;
                    int yp1 = y + 1 < n ? (y + 1) * n : -1;
                    int yp2 = y + 2 < n ? (y + 2) * n : -1;
                    for (int x = hx0; x <= hx1; x++)
                    {
                        float s = scratch128[row + x] * w2;
                        if (ym2 >= 0) s += scratch128[ym2 + x] * w0;
                        if (ym1 >= 0) s += scratch128[ym1 + x] * w1;
                        if (yp1 >= 0) s += scratch128[yp1 + x] * w3;
                        if (yp2 >= 0) s += scratch128[yp2 + x] * w4;
                        dst128[row + x] = s;
                    }
                }
            }
        }

        /// <summary>
        /// Returns true when any bit set in <paramref name="previous"/> is cleared in <paramref name="current"/>.
        /// Normal walking only ORs new bits in (<c>Guide_RevealFog</c>), so lost bits indicate a save load or room
        /// reset that must snap immediately rather than animating.
        /// </summary>
        public static bool BitmapLostBits(byte[]? previous, byte[]? current)
        {
            if (previous == null || current == null || previous.Length < BitmapBytes || current.Length < BitmapBytes)
                return false;
            for (int i = 0; i < BitmapBytes; i++)
                if ((previous[i] & ~current[i]) != 0) return true;
            return false;
        }

        /// <summary>
        /// Marks every 64x64 fog cell overlapped by the room's walkable floor triangles into <paramref name="outMask64"/>
        /// (64 ulongs = 4096 bits) and returns the number of walkable cells. Called once per fogged room load.
        /// </summary>
        public static int BuildWalkableCellMask(WalkGeometry? walk, float originX, float originZ, float cellSize, ulong[] outMask64)
        {
            if (outMask64 == null || outMask64.Length < GridSize) return 0;
            Array.Clear(outMask64, 0, GridSize);
            if (walk == null || cellSize <= 0f || walk.FloorVertices.Length == 0 || walk.FloorIndices.Length < 3)
                return 0;

            var verts = walk.FloorVertices;
            var cols = walk.FloorColours;
            var idx = walk.FloorIndices;
            float inv = 1f / cellSize;

            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
                // Skip non-walkable triangles (MapWalk.shader discards colour.r > 0.5).
                if (cols.Length > i0 && cols[i0].r > 128 && cols.Length > i1 && cols[i1].r > 128 && cols.Length > i2 && cols[i2].r > 128)
                    continue;
                Vector3 a = verts[i0], b = verts[i1], c = verts[i2];
                // Always mark the centroid so small triangles register without spilling boundary vertices into adjacent cells.
                MarkPoint(outMask64, (a.x + b.x + c.x) * (1f / 3f), (a.z + b.z + c.z) * (1f / 3f), originX, originZ, inv);

                float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
                int cx0 = Mathf.Clamp((int)Mathf.Floor((minX - originX) * inv), 0, GridSize - 1);
                int cx1 = Mathf.Clamp((int)Mathf.Floor((maxX - originX) * inv), 0, GridSize - 1);
                int cz0 = Mathf.Clamp((int)Mathf.Floor((originZ - maxZ) * inv), 0, GridSize - 1);
                int cz1 = Mathf.Clamp((int)Mathf.Floor((originZ - minZ) * inv), 0, GridSize - 1);
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    float pz = originZ - (cz + 0.5f) * cellSize;
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        float px = originX + (cx + 0.5f) * cellSize;
                        if (PointInTri2D(px, pz, a.x, a.z, b.x, b.z, c.x, c.z))
                            outMask64[cz] |= 1UL << cx;
                    }
                }
            }

            int total = 0;
            for (int r = 0; r < GridSize; r++) total += PopCount(outMask64[r]);
            return total;
        }

        /// <summary>Counts how many bits are set in both <paramref name="bitmap"/> (512 bytes) and <paramref name="walkableMask64"/>.</summary>
        public static int CountWalkableRevealed(byte[]? bitmap, ulong[]? walkableMask64)
        {
            if (bitmap == null || bitmap.Length < BitmapBytes || walkableMask64 == null || walkableMask64.Length < GridSize)
                return 0;
            int total = 0;
            for (int r = 0; r < GridSize; r++)
            {
                ulong mask = walkableMask64[r];
                if (mask == 0) continue;
                int o = r * 8;
                ulong row = (ulong)bitmap[o]
                    | ((ulong)bitmap[o + 1] << 8)
                    | ((ulong)bitmap[o + 2] << 16)
                    | ((ulong)bitmap[o + 3] << 24)
                    | ((ulong)bitmap[o + 4] << 32)
                    | ((ulong)bitmap[o + 5] << 40)
                    | ((ulong)bitmap[o + 6] << 48)
                    | ((ulong)bitmap[o + 7] << 56);
                total += PopCount(row & mask);
            }
            return total;
        }

        /// <summary>Revealed fraction in 0..1: 1 when the room has no fog; walkable share when known, else raw bitmap share.</summary>
        public static float RevealedShare(bool active, int revealedBits, int walkableRevealed, int walkableTotal)
        {
            if (!active) return 1f;
            if (walkableTotal > 0) return Mathf.Clamp01((float)walkableRevealed / walkableTotal);
            return Mathf.Clamp01((float)revealedBits / TotalCells);
        }

        /// <summary>One vertical fog wall: bottom/top corners and the horizontal normal pointing from the
        /// unrevealed cell toward the revealed one.</summary>
        public readonly struct FogWall
        {
            public readonly Vector3 BottomA, BottomB, TopA, TopB, Normal;
            public FogWall(Vector3 bottomA, Vector3 bottomB, Vector3 topA, Vector3 topB, Vector3 normal)
            {
                BottomA = bottomA; BottomB = bottomB; TopA = topA; TopB = topB; Normal = normal;
            }
        }

        /// <summary>
        /// Lane B501 (map-fog-walls): builds one vertical wall per edge where a revealed cell meets an unrevealed
        /// one (the grid border counts as unrevealed), spanning <paramref name="bottomY"/>..<paramref name="topY"/> .
        /// Clears and fills <paramref name="walls"/>; returns the wall count. Allocates nothing.
        /// </summary>
        public static int BuildVolumeWalls(byte[]? bitmap, float originX, float originZ, float cellSize, float bottomY, float topY, List<FogWall> walls)
        {
            if (walls == null) return 0;
            walls.Clear();
            if (bitmap == null || bitmap.Length < BitmapBytes || cellSize <= 0f || topY <= bottomY) return 0;
            int n = 0;
            for (int cz = 0; cz < GridSize; cz++)
            {
                float zHi = originZ - cz * cellSize; // the cell's larger z (iz grows as z decreases)
                float zLo = zHi - cellSize;
                for (int cx = 0; cx < GridSize; cx++)
                {
                    if (!IsCellRevealed(bitmap, cx, cz)) continue;
                    float xLo = originX + cx * cellSize;
                    float xHi = xLo + cellSize;
                    if (!IsCellRevealed(bitmap, cx - 1, cz))
                        AddWall(walls, xLo, zLo, xLo, zHi, -1f, 0f, bottomY, topY, ref n);
                    if (!IsCellRevealed(bitmap, cx + 1, cz))
                        AddWall(walls, xHi, zLo, xHi, zHi, 1f, 0f, bottomY, topY, ref n);
                    if (!IsCellRevealed(bitmap, cx, cz - 1))
                        AddWall(walls, xLo, zHi, xHi, zHi, 0f, 1f, bottomY, topY, ref n);
                    if (!IsCellRevealed(bitmap, cx, cz + 1))
                        AddWall(walls, xLo, zLo, xHi, zLo, 0f, -1f, bottomY, topY, ref n);
                }
            }
            return n;
        }

        private static void AddWall(List<FogWall> list, float ax, float az, float bx, float bz, float nx, float nz, float bottomY, float topY, ref int count)
        {
            list.Add(new FogWall(new Vector3(ax, bottomY, az), new Vector3(bx, bottomY, bz),
                new Vector3(ax, topY, az), new Vector3(bx, topY, bz), new Vector3(nx, 0f, nz)));
            count++;
        }

        /// <summary>
        /// Lane B501 follow-up: rim walls for a fog volume grown past the fog grid to the room's bounds (geometry
        /// such as an exit corridor can poke past the grid's edge, and the reveal lookup clamps to the nearest grid
        /// edge). One wall segment per unrevealed grid-border cell along each extended side, at the side's outer
        /// edge, spanning <paramref name="bottomY"/>..<paramref name="topY"/> and facing outward — the walls are
        /// opaque mist, so none is built where the adjacent border cell is revealed. Appends to
        /// <paramref name="walls"/>; returns the added count. Allocates nothing.
        /// </summary>
        public static int BuildVolumeRim(byte[]? bitmap, float originX, float originZ, float cellSize,
            float x0, float x1, float z0, float z1, float bottomY, float topY, List<FogWall> walls)
        {
            if (walls == null || bitmap == null || bitmap.Length < BitmapBytes || cellSize <= 0f || topY <= bottomY)
                return 0;
            float gridX1 = originX + GridSize * cellSize;
            float gridZ0 = originZ - GridSize * cellSize;
            int n = 0;
            if (x0 < originX - 1e-3f) // west of the grid
                for (int cz = 0; cz < GridSize; cz++)
                    if (!IsCellRevealed(bitmap, 0, cz))
                        AddWall(walls, x0, originZ - (cz + 1) * cellSize, x0, originZ - cz * cellSize, -1f, 0f, bottomY, topY, ref n);
            if (x1 > gridX1 + 1e-3f) // east
                for (int cz = 0; cz < GridSize; cz++)
                    if (!IsCellRevealed(bitmap, GridSize - 1, cz))
                        AddWall(walls, x1, originZ - (cz + 1) * cellSize, x1, originZ - cz * cellSize, 1f, 0f, bottomY, topY, ref n);
            if (z0 < gridZ0 - 1e-3f) // south
                for (int cx = 0; cx < GridSize; cx++)
                    if (!IsCellRevealed(bitmap, cx, GridSize - 1))
                        AddWall(walls, originX + cx * cellSize, z0, originX + (cx + 1) * cellSize, z0, 0f, -1f, bottomY, topY, ref n);
            if (z1 > originZ + 1e-3f) // north
                for (int cx = 0; cx < GridSize; cx++)
                    if (!IsCellRevealed(bitmap, cx, 0))
                        AddWall(walls, originX + cx * cellSize, z1, originX + (cx + 1) * cellSize, z1, 0f, 1f, bottomY, topY, ref n);
            return n;
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        /// <summary>
        /// Lane B501 (map-fog-walls): the fog volume's height range — the smallest and largest y over the walk mesh
        /// and room shell bounds. False when neither is finite or the range is empty.
        /// </summary>
        public static bool VolumeRange(Bounds? walk, Bounds? shell, out float bottomY, out float topY)
        {
            bottomY = float.PositiveInfinity;
            topY = float.NegativeInfinity;
            if (walk.HasValue && IsFinite(walk.Value.size))
            {
                bottomY = Mathf.Min(bottomY, walk.Value.min.y);
                topY = Mathf.Max(topY, walk.Value.max.y);
            }
            if (shell.HasValue && IsFinite(shell.Value.size))
            {
                bottomY = Mathf.Min(bottomY, shell.Value.min.y);
                topY = Mathf.Max(topY, shell.Value.max.y);
            }
            if (bottomY > topY || !float.IsFinite(bottomY) || !float.IsFinite(topY))
            {
                bottomY = topY = 0f;
                return false;
            }
            return true;
        }

        private static void MarkPoint(ulong[] mask, float x, float z, float ox, float oz, float inv)
        {
            int cx = (int)Mathf.Floor((x - ox) * inv);
            int cz = (int)Mathf.Floor((oz - z) * inv);
            if ((uint)cx < GridSize && (uint)cz < GridSize)
                mask[cz] |= 1UL << cx;
        }

        private static bool PointInTri2D(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz)
        {
            float d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz);
            float d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz);
            float d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
            bool neg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool pos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
            return !(neg && pos);
        }

        private static int PopCount(ulong x)
        {
            x -= (x >> 1) & 0x5555555555555555UL;
            x = (x & 0x3333333333333333UL) + ((x >> 2) & 0x3333333333333333UL);
            x = (x + (x >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
            return (int)((x * 0x0101010101010101UL) >> 56);
        }
    }

    /// <summary>
    /// Lane B397 (fog-reveal): per-cell eased reveal animation for Remastered fog of war (128x128 smooth mask).
    /// Each 64x64 native cell keeps its own reveal start time before the linear 3-pass Gaussian blur, so consecutive
    /// adjacent reveals while walking blend smoothly without restarting or stalling earlier cells (at x1 or x4) and
    /// newly discovered markers fade in cleanly without dipping already-revealed edge markers. Room loads, save loads
    /// (including bit losses), look switches, and toggling the setting on snap immediately. Real-time clocked
    /// (independent of game speed); zero allocations after construction and O(1) no-op once settled.
    /// </summary>
    public sealed class MapFogRevealState
    {
        /// <summary>Real-time fade duration for newly revealed fog cells (seconds).</summary>
        public const float DefaultDuration = 0.5f;
        private const int Grid = MapFog.GridSize;
        private const int CellCount = MapFog.TotalCells;
        private const int Smooth = MapFog.SmoothSize;
        private const int TexelCount = Smooth * Smooth;
        private const int BlurSupport = 6; // 3 separable 5-tap Gaussian passes -> exact 6-texel support radius

        private readonly float[] _scratchA = new float[TexelCount];
        private readonly float[] _scratchB = new float[TexelCount];
        private readonly float[] _cellStart = new float[CellCount];
        private readonly byte[] _lastBitmap = new byte[MapFog.BitmapBytes];
        private readonly float _duration;
        private bool _hasBitmap;
        private double _timeOrigin;
        private int _activeMin = CellCount;
        private int _activeMax = -1;

        public MapFogRevealState(float duration = DefaultDuration)
        {
            _duration = duration > 1e-4f ? duration : DefaultDuration;
            for (int i = 0; i < CellCount; i++) _cellStart[i] = -1f;
        }

        /// <summary>True while at least one revealed cell is still fading in.</summary>
        public bool IsAnimating => _activeMin <= _activeMax;

        /// <summary>Real-time duration of each cell's reveal fade in seconds.</summary>
        public float Duration => _duration;

        /// <summary>Cubic smoothstep easing over 0..1.</summary>
        public static float Ease(float u)
        {
            u = Mathf.Clamp01(u);
            return u * u * (3f - 2f * u);
        }

        /// <summary>Clears cached state so the next <see cref="ApplyBitmap"/> snaps immediately (room change or toggle off).</summary>
        public void Reset()
        {
            _hasBitmap = false;
            _activeMin = CellCount;
            _activeMax = -1;
            for (int i = 0; i < CellCount; i++) _cellStart[i] = -1f;
        }

        /// <summary>
        /// Applies a new 64x64 fog bitmap at real time <paramref name="now"/>, updating <paramref name="outBytes"/>
        /// (128x128 R8). Returns true if any byte of <paramref name="outBytes"/> changed.
        /// </summary>
        public bool ApplyBitmap(byte[] bitmap, double now, byte[] outBytes, bool snap)
        {
            if (bitmap == null || bitmap.Length < MapFog.BitmapBytes || outBytes == null || outBytes.Length < TexelCount)
                return false;

            bool forceSnap = snap || !_hasBitmap || MapFog.BitmapLostBits(_lastBitmap, bitmap);
            if (forceSnap)
            {
                Buffer.BlockCopy(bitmap, 0, _lastBitmap, 0, MapFog.BitmapBytes);
                _hasBitmap = true;
                _timeOrigin = now;
                _activeMin = CellCount;
                _activeMax = -1;
                for (int i = 0; i < CellCount; i++) _cellStart[i] = -1f;
                MapFog.BuildSmoothMask(bitmap, outBytes, _scratchA, _scratchB);
                return true;
            }

            if (!IsAnimating) _timeOrigin = now;
            float relNow = (float)Math.Max(0.0, now - _timeOrigin);
            int minActive = _activeMin;
            int maxActive = _activeMax;

            for (int byteIdx = 0; byteIdx < MapFog.BitmapBytes; byteIdx++)
            {
                byte added = (byte)(bitmap[byteIdx] & ~_lastBitmap[byteIdx]);
                if (added == 0) continue;
                int baseCell = byteIdx << 3;
                for (int k = 0; k < 8; k++)
                {
                    if ((added & (1 << k)) == 0) continue;
                    int c = baseCell + k;
                    _cellStart[c] = relNow;
                    if (c < minActive) minActive = c;
                    if (c > maxActive) maxActive = c;
                }
            }

            Buffer.BlockCopy(bitmap, 0, _lastBitmap, 0, MapFog.BitmapBytes);
            _activeMin = minActive;
            _activeMax = maxActive;
            if (_activeMin > _activeMax) return false;
            return ComposeActive(relNow, outBytes);
        }

        /// <summary>
        /// Advances all active cells to real time <paramref name="now"/>, updating <paramref name="outBytes"/>.
        /// O(1) no-op when settled; zero allocations. Returns true if any byte of <paramref name="outBytes"/> changed.
        /// </summary>
        public bool Tick(double now, byte[] outBytes)
        {
            if (_activeMin > _activeMax || outBytes == null || outBytes.Length < TexelCount)
                return false;

            float relNow = (float)Math.Max(0.0, now - _timeOrigin);
            return ComposeActive(relNow, outBytes);
        }

        private bool ComposeActive(float relNow, byte[] outBytes)
        {
            float invDur = 1f / _duration;
            int nextMin = CellCount, nextMax = -1;
            int dirtyMinCx = Grid, dirtyMaxCx = -1, dirtyMinCz = Grid, dirtyMaxCz = -1;

            for (int c = _activeMin; c <= _activeMax; c++)
            {
                float s = _cellStart[c];
                if (s < 0f) continue;

                int cz = c >> 6;
                int cx = c & 63;
                if (cx < dirtyMinCx) dirtyMinCx = cx;
                if (cx > dirtyMaxCx) dirtyMaxCx = cx;
                if (cz < dirtyMinCz) dirtyMinCz = cz;
                if (cz > dirtyMaxCz) dirtyMaxCz = cz;

                float u = (relNow - s) * invDur;
                if (u >= 1f)
                {
                    _cellStart[c] = -1f;
                }
                else
                {
                    if (c < nextMin) nextMin = c;
                    if (c > nextMax) nextMax = c;
                }
            }

            _activeMin = nextMin;
            _activeMax = nextMax;
            if (dirtyMinCx > dirtyMaxCx) return false;

            int ax0 = dirtyMinCx * 2;
            int ax1 = dirtyMaxCx * 2 + 1;
            int ay0 = dirtyMinCz * 2;
            int ay1 = dirtyMaxCz * 2 + 1;

            // Populate input halo (12 texels around active cells) with each cell's current eased visibility.
            const int halo = BlurSupport * 2;
            int inX0 = ax0 - halo; if (inX0 < 0) inX0 = 0;
            int inX1 = ax1 + halo; if (inX1 >= Smooth) inX1 = Smooth - 1;
            int inY0 = ay0 - halo; if (inY0 < 0) inY0 = 0;
            int inY1 = ay1 + halo; if (inY1 >= Smooth) inY1 = Smooth - 1;

            int cellX0 = inX0 >> 1, cellX1 = inX1 >> 1;
            int cellZ0 = inY0 >> 1, cellZ1 = inY1 >> 1;
            for (int cz = cellZ0; cz <= cellZ1; cz++)
            {
                int rowByte = cz * 8;
                int rowCell = cz << 6;
                int y0 = (cz * 2) * Smooth;
                int y1 = y0 + Smooth;
                for (int cx = cellX0; cx <= cellX1; cx++)
                {
                    float v;
                    if ((_lastBitmap[rowByte + (cx >> 3)] & (1 << (cx & 7))) == 0)
                    {
                        v = 0f;
                    }
                    else
                    {
                        float s = _cellStart[rowCell + cx];
                        v = s < 0f ? 1f : Ease((relNow - s) * invDur);
                    }
                    int x0 = cx * 2;
                    _scratchA[y0 + x0] = v;
                    _scratchA[y0 + x0 + 1] = v;
                    _scratchA[y1 + x0] = v;
                    _scratchA[y1 + x0 + 1] = v;
                }
            }

            MapFog.BlurPassesSubRect(_scratchA, _scratchB, ax0, ax1, ay0, ay1);

            int outX0 = ax0 - BlurSupport; if (outX0 < 0) outX0 = 0;
            int outX1 = ax1 + BlurSupport; if (outX1 >= Smooth) outX1 = Smooth - 1;
            int outY0 = ay0 - BlurSupport; if (outY0 < 0) outY0 = 0;
            int outY1 = ay1 + BlurSupport; if (outY1 >= Smooth) outY1 = Smooth - 1;

            bool changed = false;
            for (int y = outY0; y <= outY1; y++)
            {
                int row = y * Smooth;
                for (int x = outX0; x <= outX1; x++)
                {
                    int idx = row + x;
                    byte q = (byte)Mathf.RoundToInt(Mathf.Clamp01(_scratchA[idx]) * 255f);
                    if (outBytes[idx] != q)
                    {
                        outBytes[idx] = q;
                        changed = true;
                    }
                }
            }
            return changed;
        }

        /// <summary>
        /// Normalized reveal progress (0..1) for a marker at fog mask UV (<paramref name="u"/>, <paramref name="v"/>)
        /// at real time <paramref name="now"/>. Returns 1 for any cell that was already settled before the current
        /// fade (so already-revealed edge markers never dip when neighbouring cells reveal), and eases 0..1 for
        /// newly revealed cells even when immediately adjacent to already-revealed cells. Zero allocations.
        /// </summary>
        public float SampleRevealProgress(float u, float v, double now)
        {
            if (!IsAnimating) return 1f;
            if (u < 0f || u > 1f || v < 0f || v > 1f) return 1f;
            int cx = Mathf.Clamp((int)(u * Grid), 0, Grid - 1);
            int cz = Mathf.Clamp((int)(v * Grid), 0, Grid - 1);
            float s = _cellStart[cz * Grid + cx];
            if (s < 0f) return 1f;
            float relNow = (float)Math.Max(0.0, now - _timeOrigin);
            return Ease((relNow - s) / _duration);
        }
    }
}
