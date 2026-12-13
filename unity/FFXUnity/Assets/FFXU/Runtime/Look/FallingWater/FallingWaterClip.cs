// FFXU (lane R10, falling-water; shared by lane B296's probe): 60 fps frames of the screen for the checks' clips.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Every frame of a number of seconds at a 60 fps cap, half size, as <c>DIR/0000.jpg</c>... (<c>ffmpeg -framerate
    /// 60</c>), read back from the GPU and written off the main thread. Lane R10's self-test and lane B296's probe.
    /// </summary>
    internal sealed class FallingWaterClip
    {
        private readonly ConcurrentQueue<(string Path, byte[] Data, int W, int H)> _pictures = new();
        private int _pending;
        private volatile bool _stopWriter;

        /// <summary>The frame gaps of the last clip, median and p95 (ms), and its frame count.</summary>
        internal double Median, P95;
        internal int Kept;

        internal IEnumerator Record(string dir, int seconds, Action<string> progress)
        {
            Directory.CreateDirectory(dir);
            _stopWriter = false;
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var writer = new Thread(() =>
            {
                while (true)
                {
                    while (_pictures.TryDequeue(out var p))
                    {
                        var bytes = ImageConversion.EncodeArrayToJPG(p.Data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                            (uint)p.W, (uint)p.H, 0, 90);
                        File.WriteAllBytes(p.Path, bytes);
                        Interlocked.Decrement(ref _pending);
                    }
                    if (_stopWriter) break;
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            writer.Start();
            RenderTexture? rt = null, small = null;
            int kept = 0;
            var gaps = new List<double>();
            double start = Time.realtimeSinceStartupAsDouble;
            try
            {
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return new WaitForEndOfFrame();
                    gaps.Add(Time.unscaledDeltaTime * 1000);
                    int w = Screen.width, h = Screen.height;
                    if (rt == null || rt.width != w || rt.height != h)
                    {
                        if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                        if (small != null) { small.Release(); UnityEngine.Object.Destroy(small); }
                        rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                        small = new RenderTexture(Mathf.Max(w / 2, 1), Mathf.Max(h / 2, 1), 0, RenderTextureFormat.ARGB32);
                    }
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                    Graphics.Blit(rt, small);
                    string path = Path.Combine(dir, $"{kept:0000}.jpg");
                    int sw = small!.width, sh = small.height;
                    Interlocked.Increment(ref _pending);
                    AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                    {
                        if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                        // the screen grab comes back upside down where UVs start at the top (Vulkan on the test boxes)
                        var data = r.GetData<byte>().ToArray();
                        if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, sw * 4, sh);
                        _pictures.Enqueue((path, data, sw, sh));
                    });
                    kept++;
                    progress("clip");
                }
                double waitUntil = Time.realtimeSinceStartupAsDouble + 20;
                while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) { progress("clip-write"); yield return null; }
            }
            finally
            {
                _stopWriter = true;
                writer.Join(5000);
                if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                if (small != null) { small.Release(); UnityEngine.Object.Destroy(small); }
                Application.targetFrameRate = was;
                QualitySettings.vSyncCount = vsync;
            }
            gaps.Sort();
            Kept = kept;
            Median = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;
            P95 = gaps.Count > 0 ? gaps[(int)(gaps.Count * .95)] : 0;
        }

        private static void FlipRows(byte[] data, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(data, top * stride, row, 0, stride);
                Buffer.BlockCopy(data, bottom * stride, data, top * stride, stride);
                Buffer.BlockCopy(row, 0, data, bottom * stride, stride);
            }
        }
    }
}
