#nullable enable
using System;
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
        public const float DefaultCellSize = 40f;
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
        /// Discovery markers (chests, primers, exits, NPCs, creatures, save spheres) stay hidden in unrevealed cells.
        /// </summary>
        public static bool AlwaysVisibleMarker(MarkerKind kind) =>
            kind == MarkerKind.Player || kind == MarkerKind.Destination || kind == MarkerKind.Party || kind == MarkerKind.Ping;

        /// <summary>Whether <paramref name="kind"/> at <paramref name="worldPos"/> should be drawn under the current fog state.</summary>
        public static bool ShowsMarker(bool fogActive, byte[]? bitmap, float originX, float originZ, float cellSize, MarkerKind kind, Vector3 worldPos)
        {
            if (!fogActive || AlwaysVisibleMarker(kind)) return true;
            return IsWorldRevealed(bitmap, worldPos.x, worldPos.z, originX, originZ, cellSize);
        }

        /// <summary>
        /// Whether the fog mask pass should run: only when the room's guide keeps fog (<paramref name="roomHasFog"/>)
        /// AND the player's "Map › Fog of war" setting is on (<paramref name="settingEnabled"/>).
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
            const int n = SmoothSize;
            const int total = n * n;
            if (bitmap == null || bitmap.Length < BitmapBytes || dst128 == null || dst128.Length < total
                || scratchA == null || scratchA.Length < total || scratchB == null || scratchB.Length < total)
                return;

            // 1. 2x nearest upsample of the 64x64 binary bitmap into 128x128 scratchA.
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
                        scratchA[y0 + x0] = v;
                        scratchA[y0 + x0 + 1] = v;
                        scratchA[y1 + x0] = v;
                        scratchA[y1 + x0 + 1] = v;
                    }
                }
            }

            // 2. Three separable 5-tap Gaussian blur passes (zero-padded outside grid so edges fade cleanly).
            float w0 = BlurWeights[0], w1 = BlurWeights[1], w2 = BlurWeights[2], w3 = BlurWeights[3], w4 = BlurWeights[4];
            for (int pass = 0; pass < 3; pass++)
            {
                // Horizontal: scratchA -> scratchB
                for (int y = 0; y < n; y++)
                {
                    int row = y * n;
                    for (int x = 0; x < n; x++)
                    {
                        float s = scratchA[row + x] * w2;
                        if (x >= 2) s += scratchA[row + x - 2] * w0;
                        if (x >= 1) s += scratchA[row + x - 1] * w1;
                        if (x + 1 < n) s += scratchA[row + x + 1] * w3;
                        if (x + 2 < n) s += scratchA[row + x + 2] * w4;
                        scratchB[row + x] = s;
                    }
                }
                // Vertical: scratchB -> scratchA
                for (int y = 0; y < n; y++)
                {
                    int row = y * n;
                    int ym2 = y >= 2 ? (y - 2) * n : -1;
                    int ym1 = y >= 1 ? (y - 1) * n : -1;
                    int yp1 = y + 1 < n ? (y + 1) * n : -1;
                    int yp2 = y + 2 < n ? (y + 2) * n : -1;
                    for (int x = 0; x < n; x++)
                    {
                        float s = scratchB[row + x] * w2;
                        if (ym2 >= 0) s += scratchB[ym2 + x] * w0;
                        if (ym1 >= 0) s += scratchB[ym1 + x] * w1;
                        if (yp1 >= 0) s += scratchB[yp1 + x] * w3;
                        if (yp2 >= 0) s += scratchB[yp2 + x] * w4;
                        scratchA[row + x] = s;
                    }
                }
            }

            // 3. Quantize to R8.
            for (int i = 0; i < total; i++)
            {
                int b = Mathf.RoundToInt(Mathf.Clamp01(scratchA[i]) * 255f);
                dst128[i] = (byte)b;
            }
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
}
