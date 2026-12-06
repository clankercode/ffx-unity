#nullable enable
using System;
using System.Threading.Tasks;
using Unity.Collections;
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
        internal readonly struct SceneStamp
        {
            public readonly bool Valid;
            public readonly ushort Map, Story;
            public readonly byte Entrance;
            public readonly string Level, Event;
            public readonly uint EventFrame;
            public SceneStamp(ushort map, ushort story, byte entrance, string level, string ev, uint eventFrame)
            {
                Valid = true; Map = map; Story = story; Entrance = entrance;
                Level = level ?? ""; Event = ev ?? ""; EventFrame = eventFrame;
            }
        }

        private RenderTexture? _small;
        private RTHandle? _target;
        private readonly CapturePass _pass;
        private int _frame = -2, _pending, _trackedFrom = int.MaxValue;
        private SceneStamp _capturedScene;
        private bool _disposed;
        internal bool Tracking { get; private set; }

        internal SaveThumbnail() => _pass = new CapturePass(this);

        internal void Track(bool tracking)
        {
            bool was = Tracking;
            Tracking = tracking && SystemInfo.supportsAsyncGPUReadback;
            // the frame this stretch of field play began: a picture held while minimized must be from it (lane B69)
            if (Tracking && !was) _trackedFrom = Time.frameCount;
            else if (!Tracking) { _trackedFrom = int.MaxValue; _frame = -2; _capturedScene = default; }
        }

        /// <summary>Whether the picture taken at <paramref name="captured"/> may be frozen at <paramref name="now"/>: the
        /// frame just before (the field's last frame), or, while the window is minimized and throttled (Unity draws one
        /// frame in 10, lane B61), the last one drawn in the same stretch of field play, up to two pictures (about 2 s)
        /// old (lane B69).</summary>
        internal static bool Freezable(int captured, int now, int trackedFrom, bool hidden) =>
            captured == now - 1 || (hidden && captured >= 0 && captured >= trackedFrom && now - captured <= HiddenHold);

        /// <summary>Whether the scene now is the same room and continuous stretch of play as when the picture was drawn:
        /// guards a minimized save against reusing a picture from another room or from before a load.</summary>
        internal static bool SameStretch(SceneStamp captured, ushort map, ushort story, byte entrance, string level,
            string ev, uint eventFrame, bool loading) =>
            captured.Valid && !loading
            && captured.Map == map && captured.Story == story && captured.Entrance == entrance
            && string.Equals(captured.Level, level ?? "", StringComparison.Ordinal)
            && string.Equals(captured.Event, ev ?? "", StringComparison.Ordinal)
            && eventFrame >= captured.EventFrame;

        /// <summary>Frames a minimized window's last drawn picture stays good for a thumbnail: two of its pictures (one
        /// frame in <see cref="BackgroundPolicy.HiddenLoopRate"/> is drawn), and two frames' slack.</summary>
        internal const int HiddenHold = 2 * BackgroundPolicy.HiddenLoopRate + 2;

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
                var w = GameHost.Instance?.View.Current?.World;
                _owner._capturedScene = w != null
                    ? new SceneStamp(w.Map, w.Story, w.Entrance, w.Level, w.Event, w.EventFrame)
                    : default;
            }
        }

        internal Task<byte[]?>? Freeze()
        {
            if (!Tracking || _small == null || _pending != 0) return null;
            bool throttled = OnDemandRendering.renderFrameInterval > 1
                && BackgroundPolicy.GameHidden(BackgroundPower.State, !BackgroundPower.FullSpeed);
            if (!Freezable(_frame, Time.frameCount, _trackedFrom, throttled)) return null;
            if (GameHost.Instance?.View.Current?.World is { } w
                && !SameStretch(_capturedScene, w.Map, w.Story, w.Entrance, w.Level, w.Event, w.EventFrame,
                    w.MapChange || w.SceneLoading || w.MapLoading))
                return null;
            var completion = new TaskCompletionSource<byte[]?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            ++_pending;
            try
            {
                AsyncGPUReadback.Request(_small, 0, TextureFormat.RGBA32, result =>
                {
                    NativeArray<byte> copy = default;
                    try
                    {
                        if (!result.hasError && !_disposed)
                        {
                            var data = result.GetData<byte>();
                            copy = new NativeArray<byte>(data.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                            NativeArray<byte>.Copy(data, copy);
                        }
                    }
                    catch (Exception e) { Debug.LogWarning($"Could not read save thumbnail: {e.Message}"); }
                    finally
                    {
                        --_pending;
                        if (_disposed) ReleaseTexture();
                    }
                    if (!copy.IsCreated) { completion.TrySetResult(null); return; }
                    // Lane B129: PNG-encode off the main thread from unmanaged memory so post-open frames never hitch
                    // or allocate on the managed heap inside EarlyUpdate.UpdateAsyncReadbackManager.
                    _ = Task.Run(() =>
                    {
                        byte[]? png = null;
                        try
                        {
                            // The camera picture's alpha isn't coverage: blended layers and glow leave it below 1, and
                            // the PNG showed those parts see-through (the owner's quicksaves, 2026-12-04). A thumbnail
                            // is opaque.
                            Opaque(copy);
                            using var encoded = ImageConversion.EncodeNativeArrayToPNG(copy,
                                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, Width, Height);
                            png = encoded.ToArray();
                        }
                        catch (Exception e) { Debug.LogWarning($"Could not encode save thumbnail: {e.Message}"); }
                        finally { copy.Dispose(); }
                        completion.TrySetResult(png);
                    });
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

        internal static void Opaque(NativeArray<byte> rgba)
        {
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        }

        private static uint Dimension(byte[] data, int offset) =>
            (uint)data[offset] << 24 | (uint)data[offset + 1] << 16 | (uint)data[offset + 2] << 8 | data[offset + 3];
    }
}
