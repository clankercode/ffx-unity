#nullable enable
using System;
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
    /// <c>ffmpeg -framerate 60</c>).
    /// <para>Lane B455: <see cref="Frame"/> takes the picture only once the frame is drawn, which is when a coroutine
    /// resumes from <c>yield return new WaitForEndOfFrame()</c> (Unity: wait until the frame rendering is complete
    /// before capturing). Called at any other moment, from Update or LateUpdate, the screen has nothing drawn on it
    /// yet and every frame of the clip is near black (B451's airship radar clips), so such a call is refused:
    /// <see cref="Refused"/> counts it, the CSV gets a <c>refused,update,time</c> row, and one warning per clip says
    /// so. The source rule in <c>FrameClipTests</c> keeps every caller on the end-of-frame path.</para>
    /// </summary>
    internal sealed class FrameClip
    {
        private readonly string _dir;
        private readonly StreamWriter _csv;
        private readonly int _max;
        // Lane B588: the showcase clips' masters take quality 97 JPEGs or PNGs, and may keep more frames in flight
        private readonly int _quality, _maxPending;
        private readonly bool _png;
        private int _pending;
        private bool _closed, _warned;
        internal int Frames { get; private set; }
        internal int Pending => Volatile.Read(ref _pending);
        internal int Skipped { get; private set; }
        /// <summary>Lane B455: frames asked for at a moment the screen was not drawn, so not taken.</summary>
        internal int Refused { get; private set; }

        /// <summary>Tests take the place of the capture (the editor does not render in batch mode): a taken frame's
        /// update goes here instead of to the screen capture.</summary>
        internal Action<uint>? CaptureForTests { get; set; }

        // Lane B455: the frame (Time.frameCount) whose cameras have finished rendering, as the render pipeline says at
        // the end of each frame; -1 until the first one. A frame is drawn from then until the next frame starts.
        private static int _renderedFrame = -1;
        private static bool _hooked;

        /// <summary>A clip of at most <paramref name="max"/> frames in <paramref name="dir"/>: JPEGs at
        /// <paramref name="quality"/> (1..100; 88 for the checks), or lossless PNGs with <paramref name="png"/>; a frame
        /// asked for while <paramref name="maxPending"/> are still being read back or written is skipped.</summary>
        internal FrameClip(string dir, int max, int quality = 88, bool png = false, int maxPending = 24)
        {
            _dir = dir;
            _max = max;
            _quality = Math.Max(1, Math.Min(100, quality));
            _png = png;
            _maxPending = Math.Max(1, maxPending);
            Directory.CreateDirectory(dir);
            _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
            _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
            _csv.WriteLine("frame,update,real_time_s");
            if (Application.isPlaying && !_hooked) { _hooked = true; RenderPipelineManager.endFrameRendering += FrameRendered; }
        }

        /// <summary>Lane B455: whether this frame's cameras have finished rendering and the next frame has not started,
        /// the only time a capture shows the frame the self-test sees.</summary>
        internal static bool AtEndOfFrame => Drawn(Volatile.Read(ref _renderedFrame), Time.frameCount);

        /// <summary>A frame is drawn from the moment its cameras finished rendering (<paramref name="renderedFrame"/>,
        /// -1 for none) until the frame counter leaves it.</summary>
        internal static bool Drawn(int renderedFrame, int frame) => renderedFrame == frame;

        /// <summary>Notes the frame whose cameras finished rendering: the render pipeline's end-of-frame callback, or a
        /// test (the editor does not render in batch mode).</summary>
        internal static void NoteFrameRendered(int frame) => Volatile.Write(ref _renderedFrame, frame);

        private static void FrameRendered(ScriptableRenderContext context, Camera[] cameras) => NoteFrameRendered(Time.frameCount);

        /// <summary>Takes this frame's picture and logs it with <paramref name="update"/>. Call it from a coroutine
        /// after <c>yield return new WaitForEndOfFrame()</c>, once a frame; anywhere else it is refused.</summary>
        internal void Frame(uint update)
        {
            if (_closed) { Refuse(update, "the clip is closed"); return; }
            if (Frames >= _max) return;
            if (!AtEndOfFrame) { Refuse(update, "this frame is not drawn yet"); return; }
            if (Pending > _maxPending) { Skipped++; _csv.WriteLine($"skipped,{update},{Time.realtimeSinceStartupAsDouble:F4}"); return; }
            string file = Path.Combine(_dir, FileName(Frames, _png));
            _csv.WriteLine($"{Frames},{update},{Time.realtimeSinceStartupAsDouble:F4}");
            Frames++;
            if (CaptureForTests != null) { CaptureForTests(update); return; }
            Capture(file);
        }

        /// <summary>Frame <paramref name="frame"/>'s file name: four digits (more past 9999), .jpg or .png.</summary>
        internal static string FileName(int frame, bool png) => frame.ToString("0000", System.Globalization.CultureInfo.InvariantCulture) + (png ? ".png" : ".jpg");

        private void Capture(string file)
        {
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            Interlocked.Increment(ref _pending);
            int w = rt.width, h = rt.height, quality = _quality;
            bool png = _png;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (request.hasError) { Interlocked.Decrement(ref _pending); return; }
                var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var format = UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB;
                        var bytes = png
                            ? ImageConversion.EncodeNativeArrayToPNG(data, format, (uint)w, (uint)h)
                            : ImageConversion.EncodeNativeArrayToJPG(data, format, (uint)w, (uint)h, 0, quality);
                        File.WriteAllBytes(file, bytes.ToArray());
                        bytes.Dispose();
                    }
                    finally { data.Dispose(); Interlocked.Decrement(ref _pending); }
                });
            });
        }

        private void Refuse(uint update, string why)
        {
            Refused++;
            if (!_closed) _csv.WriteLine($"refused,{update},{Time.realtimeSinceStartupAsDouble:F4}");
            if (_warned) return;
            _warned = true;
            Debug.LogWarning($"ffx clip: Frame({update}) refused ({why}): the picture would not be the frame the self-test sees. "
                + "Call Frame from a coroutine after `yield return new WaitForEndOfFrame()`; each refused frame is counted. " + _dir);
        }

        /// <summary>Ends the CSV with its counts (<c>frames</c>, <c>skipped</c>, <c>refused</c>). A frame asked for after
        /// this is counted and refused.</summary>
        internal void Close()
        {
            if (_closed) return;
            _csv.WriteLine($"# frames={Frames} skipped={Skipped} refused={Refused}");
            _closed = true;
            _csv.Dispose();
        }
    }
}
