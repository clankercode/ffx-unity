#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.FrameGen
{
    /// <summary>
    /// Captures every shown movie frame to JPEG + <c>frames.csv</c> for <c>--movie-clip=DIR</c> (lane B119).
    /// Uses <see cref="AsyncGPUReadback"/> and background JPEG encoding (same pattern as B28's FrameClip)
    /// so recording does not stall the main thread or frame pacing.
    /// </summary>
    public sealed class MovieClipRecorder : IDisposable
    {
        private readonly string _dir;
        private readonly StreamWriter _csv;
        private readonly int _maxFrames;
        private readonly int _jpegQuality;
        private int _pending;
        private bool _disposed;

        public int CapturedFrames { get; private set; }
        public int SkippedFrames { get; private set; }
        public int PendingWrites => Volatile.Read(ref _pending);
        public string OutputDirectory => _dir;

        public MovieClipRecorder(string dir, int maxFrames = 1200, int jpegQuality = 90)
        {
            _dir = dir;
            _maxFrames = maxFrames;
            _jpegQuality = Mathf.Clamp(jpegQuality, 50, 100);
            Directory.CreateDirectory(dir);
            _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
            _csv.WriteLine($"# rows_from_top={!SystemInfo.graphicsUVStartsAtTop}; api={SystemInfo.graphicsDeviceType}");
            _csv.WriteLine("frame,shown_time_s,source_frame,generated,cut,wall_time_s");
        }

        /// <summary>
        /// Captures <paramref name="texture"/> (the exact shown movie texture for this frame).
        /// Converts linear/float render targets to sRGB RGBA8 on the GPU before async readback so
        /// encoded JPEGs have exact display gamma regardless of internal HDR/linear RT format.
        /// </summary>
        public void Capture(Texture texture, double shownTimeSeconds, long sourceFrame, bool generated, bool isCut, double wallTimeSeconds)
        {
            if (_disposed || texture == null || CapturedFrames >= _maxFrames) return;
            if (PendingWrites > 32)
            {
                SkippedFrames++;
                _csv.WriteLine(FormattableString.Invariant(
                    $"skipped,{shownTimeSeconds:F6},{sourceFrame},{(generated ? 1 : 0)},{(isCut ? 1 : 0)},{wallTimeSeconds:F6}"));
                return;
            }

            int w = texture.width;
            int h = texture.height;
            if (w <= 0 || h <= 0) return;

            // Blit into an sRGB-encoded ARGB32 temporary RT so linear/float textures get proper sRGB encoding.
            var desc = new RenderTextureDescriptor(w, h, GraphicsFormat.R8G8B8A8_SRGB, 0)
            {
                msaaSamples = 1,
                useMipMap = false,
                autoGenerateMips = false,
            };
            var temp = RenderTexture.GetTemporary(desc);
            var prevActive = RenderTexture.active;
            Graphics.Blit(texture, temp);
            RenderTexture.active = prevActive;

            int frameIndex = CapturedFrames++;
            string file = Path.Combine(_dir, $"{frameIndex:0000}.jpg");
            _csv.WriteLine(FormattableString.Invariant(
                $"{frameIndex},{shownTimeSeconds:F6},{sourceFrame},{(generated ? 1 : 0)},{(isCut ? 1 : 0)},{wallTimeSeconds:F6}"));

            Interlocked.Increment(ref _pending);
            int quality = _jpegQuality;
            AsyncGPUReadback.Request(temp, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(temp);
                if (request.hasError)
                {
                    Interlocked.Decrement(ref _pending);
                    return;
                }
                var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                Task.Run(() =>
                {
                    try
                    {
                        var jpg = ImageConversion.EncodeNativeArrayToJPG(
                            data, GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, quality);
                        File.WriteAllBytes(file, jpg.ToArray());
                        jpg.Dispose();
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"ffx: movie-clip: failed writing {file}: {e.Message}");
                    }
                    finally
                    {
                        data.Dispose();
                        Interlocked.Decrement(ref _pending);
                    }
                });
            });
        }

        /// <summary>Blocks up to <paramref name="timeoutMs"/> waiting for pending GPU readbacks and background JPEG writes to finish.</summary>
        public void Flush(int timeoutMs = 15000)
        {
            AsyncGPUReadback.WaitAllRequests();
            double deadline = Time.realtimeSinceStartupAsDouble + timeoutMs * 0.001;
            while (PendingWrites > 0 && Time.realtimeSinceStartupAsDouble < deadline)
                Thread.Sleep(10);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Flush(10000);
            _csv.Dispose();
        }
    }
}
