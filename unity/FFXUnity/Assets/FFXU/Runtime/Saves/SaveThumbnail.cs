#nullable enable
using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Saves
{
    internal sealed class SaveThumbnail : IDisposable
    {
        internal const int Width = 320, Height = 180;
        private RenderTexture? _small;
        private RTHandle? _target;
        private readonly CapturePass _pass;
        private int _frame = -2, _pending;
        private bool _disposed;
        private byte[] _pixels = Array.Empty<byte>();
        internal bool Tracking { get; private set; }

        internal SaveThumbnail() => _pass = new CapturePass(this);

        internal void Track(bool tracking) => Tracking = tracking && SystemInfo.supportsAsyncGPUReadback;

        internal void Enqueue(ScriptableRenderer renderer)
        {
            if (!Tracking || _disposed) return;
            if (_target == null)
            {
                _small = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                    { name = "Pre-menu save thumbnail" };
                _small.Create();
                _target = RTHandles.Alloc(_small);
            }
            renderer.EnqueuePass(_pass);
        }

        private sealed class CapturePass : ScriptableRenderPass
        {
            private readonly SaveThumbnail _owner;
            internal CapturePass(SaveThumbnail owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var destination = graph.ImportTexture(_owner._target);
                graph.AddBlitPass(resources.activeColorTexture, destination, Vector2.one, Vector2.zero,
                    passName: "Pre-menu save thumbnail");
                _owner._frame = Time.frameCount;
            }
        }

        internal Task<byte[]?>? Freeze()
        {
            if (_small == null || _frame != Time.frameCount - 1 || _pending != 0) return null;
            var completion = new TaskCompletionSource<byte[]?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            ++_pending;
            try
            {
                AsyncGPUReadback.Request(_small, 0, TextureFormat.RGBA32, result =>
                {
                    byte[]? png = null;
                    try
                    {
                        if (!result.hasError && !_disposed)
                        {
                            // The camera picture's alpha isn't coverage: blended layers and glow leave it below 1, and
                            // the PNG showed those parts see-through (the owner's quicksaves, 2026-12-04). A thumbnail
                            // is opaque.
                            // One buffer for every readback (the readback's own array may be read-only): a freeze
                            // runs each time the field gives way to a menu, not only on a save. Readbacks complete
                            // on the main thread, one at a time.
                            var data = result.GetData<byte>();
                            if (_pixels.Length != data.Length) _pixels = new byte[data.Length];
                            data.CopyTo(_pixels);
                            Opaque(_pixels);
                            png = ImageConversion.EncodeArrayToPNG(_pixels,
                                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, Width, Height);
                        }
                    }
                    catch (Exception e) { Debug.LogWarning($"Could not encode save thumbnail: {e.Message}"); }
                    finally
                    {
                        completion.TrySetResult(png);
                        --_pending;
                        if (_disposed) ReleaseTexture();
                    }
                });
            }
            catch (Exception e)
            {
                --_pending;
                Debug.LogWarning($"Could not read save thumbnail: {e.Message}");
                return null;
            }
            return completion.Task;
        }

        public void Dispose()
        {
            Track(false);
            _disposed = true;
            if (_pending == 0) ReleaseTexture();
        }

        private void ReleaseTexture()
        {
            _target?.Release();
            _target = null;
            if (_small != null) UnityEngine.Object.Destroy(_small);
            _small = null;
        }

        internal static Texture2D? Decode(byte[]? png)
        {
            if (png == null || png.Length < 24 || png.Length > 1024 * 1024
                || png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71
                || Dimension(png, 16) != Width || Dimension(png, 20) != Height) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (ImageConversion.LoadImage(texture, png, false)) return texture;
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        /// <summary>Sets every pixel's alpha (RGBA32's fourth byte) to fully opaque.</summary>
        internal static void Opaque(byte[] rgba)
        {
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        }

        private static uint Dimension(byte[] data, int offset) =>
            (uint)data[offset] << 24 | (uint)data[offset + 1] << 16 | (uint)data[offset + 2] << 8 | data[offset + 3];
    }
}
