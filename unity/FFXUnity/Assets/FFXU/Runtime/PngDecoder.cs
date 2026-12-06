// FFXU (lane B95, load-hold): parallel-safe 8-bit PNG decoder producing bottom-up RGBA32 pixels for Unity.
#nullable enable
using System;
using System.IO;
using System.IO.Compression;

namespace FFXU.Runtime
{
    /// <summary>
    /// Decodes standard 8-bit non-interlaced PNGs (color types 0, 2, 3, 4, 6; filters 0..4) directly into a
    /// bottom-up RGBA32 pixel buffer on a background thread, avoiding Unity's main-thread-only
    /// <see cref="UnityEngine.ImageConversion.LoadImage"/>. Returns <c>false</c> for unsupported variants
    /// (16-bit, sub-8-bit, interlaced, or malformed inputs) so callers can fall back to Unity's decoder.
    /// </summary>
    internal static class PngDecoder
    {
        private const int MaxDimension = 16384;
        private const long MaxPixels = 64L * 1024 * 1024;

        internal static bool TryDecodeRgbaBottomUp(byte[] png, out int width, out int height, out byte[] rgba)
        {
            width = 0;
            height = 0;
            rgba = Array.Empty<byte>();
            if (png == null || png.Length < 33) return false;
            if (png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47
                || png[4] != 0x0D || png[5] != 0x0A || png[6] != 0x1A || png[7] != 0x0A)
                return false;

            bool sawIhdr = false;
            byte bitDepth = 0, colorType = 0;
            int plteOff = -1, plteLen = 0;
            int trnsOff = -1, trnsLen = 0;
            int firstIdatOff = -1, firstIdatLen = 0;
            MemoryStream? multiIdat = null;

            int pos = 8;
            while (pos + 12 <= png.Length)
            {
                uint lenU = ReadU32BE(png, pos);
                if (lenU > int.MaxValue) { multiIdat?.Dispose(); return false; }
                int len = (int)lenU;
                uint type = ReadU32BE(png, pos + 4);
                int dataOff = pos + 8;
                if ((long)dataOff + len + 4 > png.Length) { multiIdat?.Dispose(); return false; }

                if (type == 0x49484452) // IHDR
                {
                    if (sawIhdr || len != 13) { multiIdat?.Dispose(); return false; }
                    uint wU = ReadU32BE(png, dataOff);
                    uint hU = ReadU32BE(png, dataOff + 4);
                    if (wU == 0 || hU == 0 || wU > MaxDimension || hU > MaxDimension || (long)wU * hU > MaxPixels)
                    { multiIdat?.Dispose(); return false; }
                    width = (int)wU;
                    height = (int)hU;
                    bitDepth = png[dataOff + 8];
                    colorType = png[dataOff + 9];
                    byte compression = png[dataOff + 10];
                    byte filter = png[dataOff + 11];
                    byte interlace = png[dataOff + 12];
                    if (bitDepth != 8 || compression != 0 || filter != 0 || interlace != 0)
                    { multiIdat?.Dispose(); return false; }
                    if (colorType != 0 && colorType != 2 && colorType != 3 && colorType != 4 && colorType != 6)
                    { multiIdat?.Dispose(); return false; }
                    sawIhdr = true;
                }
                else if (type == 0x504C5445) // PLTE
                {
                    if (len == 0 || len > 768 || (len % 3) != 0) { multiIdat?.Dispose(); return false; }
                    plteOff = dataOff;
                    plteLen = len;
                }
                else if (type == 0x74524E53) // tRNS
                {
                    trnsOff = dataOff;
                    trnsLen = len;
                }
                else if (type == 0x49444154) // IDAT
                {
                    if (!sawIhdr) { multiIdat?.Dispose(); return false; }
                    if (firstIdatOff < 0)
                    {
                        firstIdatOff = dataOff;
                        firstIdatLen = len;
                    }
                    else
                    {
                        if (multiIdat == null)
                        {
                            multiIdat = new MemoryStream(firstIdatLen + len);
                            multiIdat.Write(png, firstIdatOff, firstIdatLen);
                        }
                        multiIdat.Write(png, dataOff, len);
                    }
                }
                else if (type == 0x49454E44) // IEND
                {
                    break;
                }

                pos = dataOff + len + 4;
            }

            if (!sawIhdr || firstIdatOff < 0) { multiIdat?.Dispose(); return false; }
            if (colorType == 3 && plteOff < 0) { multiIdat?.Dispose(); return false; }

            byte[] zlibBuf;
            int zlibOff, zlibLen;
            if (multiIdat != null)
            {
                zlibBuf = multiIdat.GetBuffer();
                zlibOff = 0;
                zlibLen = (int)multiIdat.Length;
                multiIdat.Dispose();
            }
            else
            {
                zlibBuf = png;
                zlibOff = firstIdatOff;
                zlibLen = firstIdatLen;
            }

            // RFC 1950 zlib header: 2 bytes header + at least 4 bytes Adler32 trailer.
            if (zlibLen < 6) return false;
            byte cmf = zlibBuf[zlibOff];
            byte flg = zlibBuf[zlibOff + 1];
            if ((cmf & 0x0F) != 8 || ((cmf << 8) | flg) % 31 != 0 || (flg & 0x20) != 0)
                return false;

            int dstStride = checked(width * 4);
            var output = new byte[checked(dstStride * height)];

            try
            {
                using var mem = new MemoryStream(zlibBuf, zlibOff + 2, zlibLen - 2, writable: false);
                using var deflate = new DeflateStream(mem, CompressionMode.Decompress);

                if (colorType == 6)
                {
                    // Fast path for RGBA8 (100% of ffx-phyre textures): stream directly into bottom-up RGBA32.
                    for (int y = 0; y < height; y++)
                    {
                        int f = deflate.ReadByte();
                        if (f < 0 || f > 4) return false;
                        int dst = (height - 1 - y) * dstStride;
                        if (!ReadExact(deflate, output, dst, dstStride)) return false;
                        int prevDst = y > 0 ? (height - y) * dstStride : -1;
                        if (f != 0) UnfilterInPlace(output, dst, prevDst, dstStride, 4, f);
                    }
                    rgba = output;
                    return true;
                }

                int bpp = colorType == 2 ? 3 : colorType == 4 ? 2 : 1;
                int srcStride = checked(width * bpp);
                var curr = new byte[srcStride];
                var prev = new byte[srcStride];
                bool hasTrnsGray = colorType == 0 && trnsOff >= 0 && trnsLen == 2 && png[trnsOff] == 0;
                byte trnsGray = hasTrnsGray ? png[trnsOff + 1] : (byte)0;
                bool hasTrnsRgb = colorType == 2 && trnsOff >= 0 && trnsLen == 6
                    && png[trnsOff] == 0 && png[trnsOff + 2] == 0 && png[trnsOff + 4] == 0;
                byte trnsR = hasTrnsRgb ? png[trnsOff + 1] : (byte)0;
                byte trnsG = hasTrnsRgb ? png[trnsOff + 3] : (byte)0;
                byte trnsB = hasTrnsRgb ? png[trnsOff + 5] : (byte)0;
                int paletteEntries = plteLen / 3;

                for (int y = 0; y < height; y++)
                {
                    int f = deflate.ReadByte();
                    if (f < 0 || f > 4) return false;
                    if (!ReadExact(deflate, curr, 0, srcStride)) return false;
                    if (f != 0) UnfilterRow(curr, y > 0 ? prev : null, srcStride, bpp, f);

                    int dst = (height - 1 - y) * dstStride;
                    switch (colorType)
                    {
                        case 0: // Grayscale
                            for (int x = 0; x < width; x++)
                            {
                                byte g = curr[x];
                                output[dst++] = g;
                                output[dst++] = g;
                                output[dst++] = g;
                                output[dst++] = hasTrnsGray && g == trnsGray ? (byte)0 : (byte)255;
                            }
                            break;
                        case 2: // RGB
                            for (int x = 0, s = 0; x < width; x++, s += 3)
                            {
                                byte r = curr[s], g = curr[s + 1], b = curr[s + 2];
                                output[dst++] = r;
                                output[dst++] = g;
                                output[dst++] = b;
                                output[dst++] = hasTrnsRgb && r == trnsR && g == trnsG && b == trnsB ? (byte)0 : (byte)255;
                            }
                            break;
                        case 3: // Indexed
                            for (int x = 0; x < width; x++)
                            {
                                int idx = curr[x];
                                if (idx >= paletteEntries) return false;
                                int p = plteOff + idx * 3;
                                output[dst++] = png[p];
                                output[dst++] = png[p + 1];
                                output[dst++] = png[p + 2];
                                output[dst++] = trnsOff >= 0 && idx < trnsLen ? png[trnsOff + idx] : (byte)255;
                            }
                            break;
                        case 4: // Grayscale + Alpha
                            for (int x = 0, s = 0; x < width; x++, s += 2)
                            {
                                byte g = curr[s];
                                output[dst++] = g;
                                output[dst++] = g;
                                output[dst++] = g;
                                output[dst++] = curr[s + 1];
                            }
                            break;
                    }

                    var tmp = prev;
                    prev = curr;
                    curr = tmp;
                }

                rgba = output;
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        private static void UnfilterInPlace(byte[] buf, int dst, int prevDst, int stride, int bpp, int filter)
        {
            switch (filter)
            {
                case 1: // Sub
                    for (int i = bpp; i < stride; i++)
                        buf[dst + i] = (byte)(buf[dst + i] + buf[dst + i - bpp]);
                    break;
                case 2: // Up
                    if (prevDst < 0) break;
                    for (int i = 0; i < stride; i++)
                        buf[dst + i] = (byte)(buf[dst + i] + buf[prevDst + i]);
                    break;
                case 3: // Average
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? buf[dst + i - bpp] : 0;
                        int b = prevDst >= 0 ? buf[prevDst + i] : 0;
                        buf[dst + i] = (byte)(buf[dst + i] + ((a + b) >> 1));
                    }
                    break;
                case 4: // Paeth
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? buf[dst + i - bpp] : 0;
                        int b = prevDst >= 0 ? buf[prevDst + i] : 0;
                        int c = i >= bpp && prevDst >= 0 ? buf[prevDst + i - bpp] : 0;
                        buf[dst + i] = (byte)(buf[dst + i] + Paeth(a, b, c));
                    }
                    break;
            }
        }

        private static void UnfilterRow(byte[] curr, byte[]? prev, int stride, int bpp, int filter)
        {
            switch (filter)
            {
                case 1: // Sub
                    for (int i = bpp; i < stride; i++)
                        curr[i] = (byte)(curr[i] + curr[i - bpp]);
                    break;
                case 2: // Up
                    if (prev == null) break;
                    for (int i = 0; i < stride; i++)
                        curr[i] = (byte)(curr[i] + prev[i]);
                    break;
                case 3: // Average
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? curr[i - bpp] : 0;
                        int b = prev != null ? prev[i] : 0;
                        curr[i] = (byte)(curr[i] + ((a + b) >> 1));
                    }
                    break;
                case 4: // Paeth
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? curr[i - bpp] : 0;
                        int b = prev != null ? prev[i] : 0;
                        int c = i >= bpp && prev != null ? prev[i - bpp] : 0;
                        curr[i] = (byte)(curr[i] + Paeth(a, b, c));
                    }
                    break;
            }
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = p >= a ? p - a : a - p;
            int pb = p >= b ? p - b : b - p;
            int pc = p >= c ? p - c : c - p;
            return pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
        }

        private static bool ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, offset + read, count - read);
                if (n <= 0) return false;
                read += n;
            }
            return true;
        }

        private static uint ReadU32BE(byte[] b, int o) =>
            ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
    }
}
