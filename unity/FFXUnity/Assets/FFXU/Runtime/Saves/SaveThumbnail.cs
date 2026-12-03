#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Saves
{
    internal static class SaveThumbnail
    {
        internal const int Width = 320, Height = 180;

        // The caller supplies the camera image before UI compositing. Request
        // readback while it is still valid; the small copy owns its lifetime.
        internal static void Capture(RenderTexture source, Action<byte[]?> complete)
        {
            if (!SystemInfo.supportsAsyncGPUReadback) { complete(null); return; }
            var small = RenderTexture.GetTemporary(Width, Height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(source, small);
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, result =>
            {
                byte[]? png = null;
                try
                {
                    if (!result.hasError)
                    {
                        using var encoded = ImageConversion.EncodeNativeArrayToPNG(result.GetData<byte>(),
                            UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, Width, Height);
                        png = encoded.ToArray();
                    }
                }
                finally { RenderTexture.ReleaseTemporary(small); }
                complete(png);
            });
        }

        internal static Texture2D? Decode(byte[]? png)
        {
            if (png == null || png.Length < 24 || png.Length > 1024 * 1024
                || png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71
                || Dimension(png, 16) != Width || Dimension(png, 20) != Height) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (ImageConversion.LoadImage(texture, png, true)) return texture;
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        private static uint Dimension(byte[] data, int offset) =>
            (uint)data[offset] << 24 | (uint)data[offset + 1] << 16 | (uint)data[offset + 2] << 8 | data[offset + 3];
    }
}
