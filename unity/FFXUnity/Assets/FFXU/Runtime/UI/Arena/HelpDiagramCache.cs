#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI.Arena
{
    /// <summary>
    /// Loads localized FFX <c>helpgra</c> diagram textures (<c>help5.dds.phyre</c>–<c>help16.dds.phyre</c>) on demand
    /// from the player's own <c>FFX_Data.vbf</c> through <see cref="TextureFetcher"/>, auto-crops transparent power-of-two
    /// margins, caches the resulting <see cref="Texture2D"/>s per <c>(language, picId)</c>, and disposes every owned
    /// texture cleanly on shutdown (lane B304, <c>tutorial-machines</c>).
    /// </summary>
    internal sealed class HelpDiagramCache : IDisposable
    {
        private const byte OpaqueThreshold = 4;
        private const int CropPadding = 2;

        private readonly Dictionary<(int Lang, int PicId), Texture2D?> _cache = new Dictionary<(int, int), Texture2D?>();
        private (int Lang, int PicId) _pendingKey;
        private int _pendingStage;
        private Task<TextureResult?>? _pendingTask;
        private bool _disposed;

        /// <summary>
        /// Maps FFX's <c>World.Language</c> byte to the <c>ps3data</c> help folder name used by
        /// <c>getSa_MenuTextureName</c> (<c>ffx-system/src/files.rs</c>).
        /// </summary>
        internal static string FolderForLanguage(int language) => language switch
        {
            0 => "help",
            1 => "help_us",
            2 => "help_fr",
            3 => "help_es",
            4 => "help_de",
            5 => "help_it",
            9 => "help_kr",
            10 => "help_ch",
            _ => "help_us",
        };

        /// <summary>VBF archive path for localized help illustration <paramref name="picId"/> (<c>5..16</c>).</summary>
        internal static string ArchivePath(int language, int picId) =>
            "ffx_data/gamedata/ps3data/" + FolderForLanguage(language) + "/helpgra/d3d11/help" + picId + ".dds.phyre";

        /// <summary>
        /// Computes the tight bounding box of pixels with alpha &gt; <see cref="OpaqueThreshold"/>, padded by
        /// <see cref="CropPadding"/> pixels. Falls back to the full rect when the image is empty or invalid.
        /// </summary>
        internal static void CropOpaqueBounds(
            byte[] rgba, int width, int height,
            out int cropX, out int cropY, out int cropW, out int cropH)
        {
            cropX = 0;
            cropY = 0;
            cropW = width;
            cropH = height;
            if (rgba == null || width <= 0 || height <= 0 || rgba.LongLength < 4L * width * height)
                return;

            int minX = width, minY = height, maxX = -1, maxY = -1;
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < width; x++)
                {
                    if (rgba[row + x * 4 + 3] > OpaqueThreshold)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            if (maxX < minX || maxY < minY)
                return;

            int x0 = Math.Max(0, minX - CropPadding);
            int y0 = Math.Max(0, minY - CropPadding);
            int x1 = Math.Min(width - 1, maxX + CropPadding);
            int y1 = Math.Min(height - 1, maxY + CropPadding);
            cropX = x0;
            cropY = y0;
            cropW = x1 - x0 + 1;
            cropH = y1 - y0 + 1;
        }

        /// <summary>
        /// Extracts <c>(cropX, cropY, cropW, cropH)</c> from top-down RGBA <paramref name="src"/> into a tightly packed
        /// bottom-up RGBA buffer ready for Unity <see cref="Texture2D.SetPixelData{T}(T[], int, int)"/>.
        /// </summary>
        internal static byte[] CopyCroppedFlipped(byte[] src, int srcW, int srcH, int cropX, int cropY, int cropW, int cropH)
        {
            var dst = new byte[cropW * cropH * 4];
            int srcStride = srcW * 4;
            int dstStride = cropW * 4;
            for (int y = 0; y < cropH; y++)
            {
                int sy = cropY + (cropH - 1 - y);
                if ((uint)sy >= (uint)srcH) continue;
                Buffer.BlockCopy(src, sy * srcStride + cropX * 4, dst, y * dstStride, dstStride);
            }
            return dst;
        }

        /// <summary>True while an asynchronous diagram texture load is in flight.</summary>
        internal bool HasPending => _pendingTask != null;

        /// <summary>
        /// Looks up or asynchronously requests <c>help{picId}.dds.phyre</c> for <paramref name="language"/>.
        /// Zero allocations once cached or while an existing request is still running.
        /// </summary>
        internal bool TryGetOrRequest(int language, int picId, out Texture2D? texture)
        {
            texture = null;
            if (_disposed || picId <= 0) return false;
            var key = (language, picId);
            if (_cache.TryGetValue(key, out texture))
                return texture != null;

            if (_pendingTask != null)
            {
                if (_pendingTask.IsCompleted)
                {
                    var done = _pendingTask;
                    var doneKey = _pendingKey;
                    int stage = _pendingStage;
                    _pendingTask = null;
                    _pendingStage = 0;
                    var res = done.IsCompletedSuccessfully ? done.Result : null;
                    if (res != null && res.width > 0 && res.height > 0 && res.Pixels.LongLength == 4L * res.width * res.height)
                    {
                        var uploaded = UploadCropped(res, doneKey.PicId);
                        _cache[doneKey] = uploaded;
                        if (doneKey == key)
                        {
                            texture = uploaded;
                            return uploaded != null;
                        }
                    }
                    else if (stage == 1 && doneKey.Lang != 1 && StateView3D.Instance?.TextureRequests is { } fallbackFetch)
                    {
                        _pendingKey = doneKey;
                        _pendingStage = 2;
                        _pendingTask = fallbackFetch.Request("runtime", ArchivePath(1, doneKey.PicId), 0);
                        return false;
                    }
                    else
                    {
                        _cache[doneKey] = null;
                    }
                }
                else
                {
                    return false;
                }
            }

            if (_cache.TryGetValue(key, out texture))
                return texture != null;

            if (StateView3D.Instance?.Library is not { Open: true } lib) return false;
            if (lib.TextureRequests is not { } fetch) return false;
            _pendingKey = key;
            _pendingStage = 1;
            _pendingTask = fetch.Request("runtime", ArchivePath(language, picId), 0);
            return false;
        }

        /// <summary>Polls an in-flight load (zero allocations while incomplete); returns true on completion.</summary>
        internal bool PollPending()
        {
            if (_disposed || _pendingTask == null || !_pendingTask.IsCompleted) return false;
            var key = _pendingKey;
            TryGetOrRequest(key.Lang, key.PicId, out _);
            return true;
        }

        private static Texture2D UploadCropped(TextureResult r, int picId)
        {
            CropOpaqueBounds(r.Pixels, r.width, r.height, out int cx, out int cy, out int cw, out int ch);
            byte[] cropped = CopyCroppedFlipped(r.Pixels, r.width, r.height, cx, cy, cw, ch);
            var tex = new Texture2D(cw, ch, TextureFormat.RGBA32, true, false)
            {
                name = "ffxu-help-" + picId,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixelData(cropped, 0);
            tex.Apply(true, true);
            return tex;
        }

        /// <summary>Number of cached entries (textures and remembered misses); for tests.</summary>
        internal int CountForTest => _cache.Count;

        /// <summary>
        /// Frees every cached texture and forgets any in-flight load, but stays usable: the page calls this when it
        /// closes (menu shut, room change, battle, F7 reload), so a closed Sphere Monitor or Help screen holds no
        /// diagram memory. A late result of a dropped load completes into nothing.
        /// </summary>
        internal void Clear()
        {
            _pendingTask = null;
            _pendingStage = 0;
            foreach (var kv in _cache)
            {
                if (kv.Value == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(kv.Value);
                else UnityEngine.Object.DestroyImmediate(kv.Value);
            }
            _cache.Clear();
        }

        /// <summary>Test seam: stores <paramref name="texture"/> as if it had been loaded for the key.</summary>
        internal void PutForTest(int language, int picId, Texture2D? texture) => _cache[(language, picId)] = texture;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Clear();
        }
    }
}
