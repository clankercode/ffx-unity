#nullable enable
using System.IO;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// A self-check's clip (lane B28): each frame it is given, read back from the GPU without waiting and written as
    /// JPEG on a worker thread, so it does not slow what it records; each frame's update and real time go to
    /// <c>frames.csv</c>, whose first line says whether the rows were read bottom first (flip them when encoding with
    /// <c>ffmpeg -framerate 60</c>). Call <see cref="Frame"/> after the frame is drawn (at the end of the frame).
    /// </summary>
    internal sealed class FrameClip
    {
        private readonly string _dir;
        private readonly StreamWriter _csv;
        private readonly int _max;
        private int _pending;
        internal int Frames { get; private set; }
        internal int Pending => Volatile.Read(ref _pending);
        internal int Skipped { get; private set; }

        internal FrameClip(string dir, int max)
        {
            _dir = dir;
            _max = max;
            Directory.CreateDirectory(dir);
            _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
            _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
            _csv.WriteLine("frame,update,real_time_s");
        }

        internal void Frame(uint update)
        {
            if (Frames >= _max) return;
            if (Pending > 24) { Skipped++; _csv.WriteLine($"skipped,{update},{Time.realtimeSinceStartupAsDouble:F4}"); return; }
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            string file = Path.Combine(_dir, $"{Frames:0000}.jpg");
            _csv.WriteLine($"{Frames},{update},{Time.realtimeSinceStartupAsDouble:F4}");
            Frames++;
            Interlocked.Increment(ref _pending);
            int w = rt.width, h = rt.height;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (request.hasError) { Interlocked.Decrement(ref _pending); return; }
                var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                        File.WriteAllBytes(file, jpg.ToArray());
                        jpg.Dispose();
                    }
                    finally { data.Dispose(); Interlocked.Decrement(ref _pending); }
                });
            });
        }

        internal void Close() => _csv.Dispose();
    }
}
