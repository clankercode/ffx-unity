// FFXU (lane B136, fire-screen): measures what a catalogued fire draws on screen in the Classic look.
// Each fire's own Classic draws (its quads, with their texture, colour form and blend, in the game's order) are drawn
// alone into a small tile, framed on the fire as the player's camera sees it, once over black and once over a dark
// grey. The read-back gives the light the fire adds (over black), how much of what is behind it the fire hides and
// darkens (the grey tile), its colour and how much of its box it covers. A fire is probed a few times while its size
// settles (FireRuntime.MeasuredSlot), never every frame and never in the Classic look.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXU.Runtime.Effects;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Fire
{
    /// <summary>One probe of a fire's Classic draws on screen (<see cref="FireScreenProbe"/>).</summary>
    internal struct FireScreenSample
    {
        /// <summary>Mean light the fire adds over its lit pixels (luminance of the tile over black, 0..1).</summary>
        public float MeanLum;
        /// <summary>95th percentile of that light over the lit pixels (0..1).</summary>
        public float PeakLum;
        /// <summary>Share of the fire's projected box that it lights or darkens (0..1).</summary>
        public float Coverage;
        /// <summary>Mean opacity over the covered pixels: how much of what is behind it the fire hides (0..1).</summary>
        public float Opacity;
        /// <summary>Mean darkening of the dark-grey background over the covered pixels (0 = never darker, 1 = black).</summary>
        public float Darkening;
        /// <summary>Share of the covered pixels that end darker than the dark-grey background: the fire's dark smoke.</summary>
        public float SmokeShare;
        /// <summary>Share of the lit pixels whose light is dim and grey: the fire's pale smoke.</summary>
        public float GreyShare;
        /// <summary>Mean colour of the light over the lit pixels, scaled so the largest channel is 1.</summary>
        public float R, G, B;
        /// <summary>The light the fire adds summed over its box on the real screen (luminance × screen pixels).</summary>
        public float Total;
        public int LitPixels;
        public int CoveredPixels;
    }

    internal sealed class FireScreenProbe : IDisposable
    {
        /// <summary>Tile side in pixels; the fire's projected box is stretched over it.</summary>
        internal const int Tile = 48;
        // one row: tiles are told apart by column only, so an API that reads rows back flipped can't swap two fires.
        // 2 tiles per batch keeps every single probe frame well under 2 ms of extra main-thread work.
        private const int Cols = 2;
        private const int Rows = 1;
        /// <summary>Fires probed in one batch (one tile each, one read-back pair per batch).</summary>
        internal const int MaxTiles = Cols * Rows;
        /// <summary>Frames to wait before abandoning an in-flight read-back that never returns.</summary>
        internal const int ReadbackTimeoutFrames = 120;
        private const int MaxVertices = 16384;
        private const int MaxIndices = 49152;
        private const int MaxParts = 256;
        /// <summary>
        /// The second atlas's background in UNorm (matching ClassicPost's R8G8B8A8_UNorm render target):
        /// dark enough that additive light rarely clips it, bright enough to see a fire darken it. The value the
        /// device really cleared to is read back from the atlas's last tile, which nothing draws on.
        /// </summary>
        internal const float GreyClear = 0.50f;
        /// <summary>A pixel the fire adds at least this much luminance to is lit.</summary>
        internal const float LitThreshold = 0.03f;
        /// <summary>A pixel at least this much darker than the grey background is darkened (smoke).</summary>
        internal const float DarkThreshold = 0.02f;
        /// <summary>A pixel whose opacity is at least this much is covered even when neither lit nor darkened.</summary>
        internal const float OpaqueThreshold = 0.08f;
        /// <summary>Lit pixels dimmer than this whose colour is nearly grey are pale smoke, not flame.</summary>
        internal const float GreyMaxLum = 0.40f;
        internal const float GreyMaxSaturation = 0.30f;

        private struct Job
        {
            public int Key;
            public int Generation;
            public float ScreenArea;
            public Matrix4x4 View;
            public Matrix4x4 Projection;
            public Vector3 Eye;
            public float Near;
            public float Far;
            public int FirstPart;
            public int PartCount;
        }

        private readonly Job[] _jobs = new Job[MaxTiles];
        private int _jobCount;
        private readonly (Material Material, int Submesh)[] _parts = new (Material, int)[MaxParts];
        private int _partCount;
        private readonly Vector3[] _positions = new Vector3[MaxVertices];
        private readonly Color[] _colours = new Color[MaxVertices];
        private readonly Vector2[] _uvs = new Vector2[MaxVertices];
        private readonly Vector4[] _starts = new Vector4[MaxVertices];
        private readonly int[] _indices = new int[MaxIndices];
        private readonly int[] _partFirst = new int[MaxParts + 1];
        private int _vertexCount;
        private int _indexCount;

        private Mesh? _mesh;
        private RenderTexture? _black;
        private RenderTexture? _grey;
        private readonly CommandBuffer _cmd = new CommandBuffer { name = "FFXU fire screen probe" };

        private enum FlightState : byte { Idle, Rendered, Reading }

        // the batch in flight: rendered on one frame, read back on the next (no same-frame GPU flush), polled until done or timed out
        private readonly Job[] _flight = new Job[MaxTiles];
        private int _flightCount;
        private FlightState _state;
        private int _flightFrame;
        private bool _blackDone, _greyDone, _failed, _hasRequests;
        private AsyncGPUReadbackRequest _blackReq;
        private AsyncGPUReadbackRequest _greyReq;
        private NativeArray<byte> _blackPixels;
        private NativeArray<byte> _greyPixels;

        private readonly List<(int Key, int Generation, FireScreenSample Sample)> _results = new(MaxTiles);
        private bool _disposed;

        // per-frame main-thread work tracking (zero allocation, for the cost report)
        private int _accumFrame = -1;
        private double _accumMs;
        internal double MaxFrameMs { get; private set; }
        internal int MaxFrame { get; private set; }
        internal double MaxEnsureMs { get; private set; }
        internal double MaxFlushMs { get; private set; }
        internal double MaxPollMs { get; private set; }
        internal double TotalMs { get; private set; }
        internal int WorkFrames { get; private set; }
        internal int LastActiveFrame { get; private set; } = -1;
        internal bool ResourcesReady => _mesh != null && _black != null && _grey != null;

        /// <summary>Probes done since start (for the checks and the cost report).</summary>
        internal int Batches { get; private set; }
        internal int Probes { get; private set; }
        internal int Failures { get; private set; }

        internal FireScreenProbe() { }

        /// <summary>Whether this device can run the probe at all (a GPU and asynchronous read-backs).</summary>
        internal static bool Supported =>
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && SystemInfo.supportsAsyncGPUReadback;

        /// <summary>A batch is drawn and its read-backs are not back yet: nothing new can be queued.</summary>
        internal bool Busy => _state != FlightState.Idle;
        internal int Queued => _jobCount;

        private double RecordWork(long startTicks)
        {
            double ms = (Stopwatch.GetTimestamp() - startTicks) * (1000.0 / Stopwatch.Frequency);
            int frame = Time.frameCount;
            LastActiveFrame = frame;
            TotalMs += ms;
            if (frame != _accumFrame)
            {
                _accumFrame = frame;
                _accumMs = ms;
                WorkFrames++;
            }
            else _accumMs += ms;
            if (_accumMs > MaxFrameMs) { MaxFrameMs = _accumMs; MaxFrame = frame; }
            return ms;
        }

        /// <summary>Allocates the probe's mesh and render targets on their own frame before the first draw batch.</summary>
        internal bool WarmUp()
        {
            if (_disposed) return false;
            if (ResourcesReady) return true;
            long t0 = Stopwatch.GetTimestamp();
            bool ok = EnsureResources();
            double ms = RecordWork(t0);
            if (ms > MaxEnsureMs) MaxEnsureMs = ms;
            return ok;
        }

        /// <summary>
        /// Queues fire <paramref name="id"/> (plus optional co-located partner draws) from <paramref name="view"/>'s
        /// capture, framed by <paramref name="camera"/>. False when the batch is full or busy, the fire draws nothing,
        /// a texture of it is still loading, or its box is behind the camera; the caller tries again later.
        /// </summary>
        internal bool Queue(EffectDrawView view, Func<int, string?> idOf, string id, string? mirroredId, Camera camera,
            int key, int generation, string? extraId1 = null, string? extraId2 = null)
        {
            if (_disposed || _state != FlightState.Idle || _jobCount >= MaxTiles || view == null || camera == null) return false;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                return QueueInner(view, idOf, id, mirroredId, extraId1, extraId2, camera, key, generation);
            }
            finally { RecordWork(t0); }
        }

        private bool QueueInner(EffectDrawView view, Func<int, string?> idOf, string id, string? mirroredId,
            string? extraId1, string? extraId2, Camera camera, int key, int generation)
        {
            var frame = view.Capture;
            int vertLimit = Math.Min(frame.VertexCount, Math.Min(frame.Positions.Length, frame.Colours.Length));
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            int v0 = _vertexCount, i0 = _indexCount, p0 = _partCount;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.LineList || d.Vertices == 0 || d.IndexCount < 3 || d.First < 0 || d.IndexFirst < 0) continue;
                string? did = idOf(i);
                if (!FireDetector.MatchesAnyId(did, id, mirroredId, extraId1, extraId2))
                    continue;
                var look = EffectDrawView.LookOf(d, frame.Blends);
                if (look.Mask == 0 || d.Texture == EffectDrawView.FrameBufferName) continue;
                if (look.Textured && (string.IsNullOrEmpty(d.Texture) || d.Texture == "NoTexture")) continue;
                var material = view.ProbeMaterial(i);
                if (material == null) { Rewind(v0, i0, p0); return false; } // its texture is still loading
                if (_partCount >= MaxParts || _vertexCount + d.Vertices > MaxVertices) { Rewind(v0, i0, p0); return false; }
                int first = _indexCount;
                int baseV = _vertexCount;
                int end = Math.Min(d.First + d.Vertices, vertLimit);
                for (int v = d.First; v < end; v++)
                {
                    int o = baseV + (v - d.First);
                    var p = frame.Positions[v];
                    var c = frame.Colours[v];
                    _positions[o] = p;
                    _colours[o] = c;
                    _uvs[o] = v < frame.Uvs.Length ? frame.Uvs[v] : default;
                    _starts[o] = new Vector4(c.r, c.g, c.b, c.a);
                }
                int idxEnd = Math.Min(d.IndexFirst + d.IndexCount, frame.Indices.Length);
                for (int k = d.IndexFirst; k + 2 < idxEnd; k += 3)
                {
                    int a = frame.Indices[k], b = frame.Indices[k + 1], c = frame.Indices[k + 2];
                    if (a >= d.Vertices || b >= d.Vertices || c >= d.Vertices || a == b || b == c || a == c) continue;
                    int va = d.First + a, vb = d.First + b, vc = d.First + c;
                    if (va >= end || vb >= end || vc >= end) continue;
                    if (!EffectDrawView.Blendable(frame.Positions[va], frame.Colours[va])
                        || !EffectDrawView.Blendable(frame.Positions[vb], frame.Colours[vb])
                        || !EffectDrawView.Blendable(frame.Positions[vc], frame.Colours[vc]))
                        continue;
                    if (_indexCount + 3 > MaxIndices) { Rewind(v0, i0, p0); return false; }
                    // the same winding the Classic look draws (X mirror reverses it)
                    _indices[_indexCount++] = baseV + a;
                    _indices[_indexCount++] = baseV + c;
                    _indices[_indexCount++] = baseV + b;
                    Grow(ref min, ref max, frame.Positions[va]);
                    Grow(ref min, ref max, frame.Positions[vb]);
                    Grow(ref min, ref max, frame.Positions[vc]);
                }
                _vertexCount = baseV + Math.Max(0, end - d.First);
                if (_indexCount == first) continue;
                // merge consecutive draws of the same fire that share a material into one submesh (like EffectDrawView.Build)
                if (_partCount > p0 && ReferenceEquals(_parts[_partCount - 1].Material, material)) continue;
                _partFirst[_partCount] = first;
                _parts[_partCount++] = (material, 0);
            }
            if (_partCount == p0) { Rewind(v0, i0, p0); return false; }

            var vp = camera.projectionMatrix * camera.worldToCameraMatrix;
            if (!TileCrop(vp, min, max, out var crop, out var ndc)) { Rewind(v0, i0, p0); return false; }
            float screenArea = Mathf.Max(1f, ndc.width * ndc.height * 0.25f * camera.pixelWidth * camera.pixelHeight);
            _jobs[_jobCount++] = new Job
            {
                Key = key,
                Generation = generation,
                ScreenArea = screenArea,
                View = camera.worldToCameraMatrix,
                Projection = crop * camera.projectionMatrix,
                Eye = camera.transform.position,
                Near = camera.nearClipPlane,
                Far = camera.farClipPlane,
                FirstPart = p0,
                PartCount = _partCount - p0,
            };
            return true;
        }

        private void Rewind(int v, int i, int p)
        {
            _vertexCount = v;
            _indexCount = i;
            _partCount = p;
        }

        private static void Grow(ref Vector3 min, ref Vector3 max, Vector3 p)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        /// <summary>
        /// Lane B136: the clip-space matrix that stretches the projected box of [<paramref name="min"/>,
        /// <paramref name="max"/>] (seen through <paramref name="viewProj"/>) over the whole viewport, with a small
        /// margin. False when a corner is behind the camera or the box is degenerate.
        /// </summary>
        internal static bool TileCrop(in Matrix4x4 viewProj, Vector3 min, Vector3 max, out Matrix4x4 crop, out Rect ndc)
        {
            crop = Matrix4x4.identity;
            ndc = default;
            if (!(min.x <= max.x && min.y <= max.y && min.z <= max.z)) return false;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int c = 0; c < 8; c++)
            {
                var p = new Vector4((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z, 1f);
                var q = viewProj * p;
                if (!(q.w > 1e-3f)) return false;
                float x = q.x / q.w, y = q.y / q.w;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
            }
            float w = x1 - x0, h = y1 - y0;
            if (!(w > 1e-5f && h > 1e-5f) || w > 64f || h > 64f) return false;
            // Lane B161: clamp overflowing wide fires (e.g. klyt10's 140u pit) to the visible viewport so the probe
            // measures the fire at screen resolution instead of shrinking it into a tiny speck inside the 48x48 tile.
            if (x1 > -1f && x0 < 1f && y1 > -1f && y0 < 1f)
            {
                if (x0 < -1f) x0 = -1f;
                if (x1 > 1f) x1 = 1f;
                if (y0 < -1f) y0 = -1f;
                if (y1 > 1f) y1 = 1f;
                w = x1 - x0;
                h = y1 - y0;
                if (!(w > 1e-4f && h > 1e-4f)) return false;
            }
            // a small margin so the fire's edge pixels stay inside the tile
            float mx = w * 0.04f, my = h * 0.04f;
            x0 -= mx; x1 += mx; y0 -= my; y1 += my;
            w = x1 - x0; h = y1 - y0;
            ndc = new Rect(x0, y0, w, h);
            float sx = 2f / w, sy = 2f / h;
            crop.m00 = sx; crop.m03 = -(x0 + x1) / w;
            crop.m11 = sy; crop.m13 = -(y0 + y1) / h;
            return true;
        }

        /// <summary>Draws the queued fires (one tile each, over black and over grey); read-backs are requested on the next frame.</summary>
        internal void Flush()
        {
            if (_disposed || _jobCount == 0 || _state != FlightState.Idle) return;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                if (!EnsureResources()) { ClearQueue(); return; }

                _mesh!.Clear(true);
                _mesh.SetVertices(_positions, 0, _vertexCount, MeshUpdateFlags.DontRecalculateBounds);
                _mesh.SetColors(_colours, 0, _vertexCount, MeshUpdateFlags.DontRecalculateBounds);
                _mesh.SetUVs(0, _uvs, 0, _vertexCount, MeshUpdateFlags.DontRecalculateBounds);
                // the blend's starts (TEXCOORD1/2) are the vertices themselves: drawn as they are whatever _ffx_fx_t is
                _mesh.SetUVs(1, _positions, 0, _vertexCount, MeshUpdateFlags.DontRecalculateBounds);
                _mesh.SetUVs(2, _starts, 0, _vertexCount, MeshUpdateFlags.DontRecalculateBounds);
                _mesh.indexFormat = IndexFormat.UInt32;
                _mesh.subMeshCount = _partCount;
                _partFirst[_partCount] = _indexCount;
                for (int p = 0; p < _partCount; p++)
                    _mesh.SetIndices(_indices, _partFirst[p], _partFirst[p + 1] - _partFirst[p], MeshTopology.Triangles, p, false);
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);

                _cmd.Clear();
                // lane B207: the room's see-through circle and 2D scenery clip are not the probe's
                var roomClip = OffscreenRoomClip.Begin(_cmd);
                Record(_black!, Color.black);
                Record(_grey!, new Color(GreyClear, GreyClear, GreyClear, 0f));
                OffscreenRoomClip.End(_cmd, in roomClip);
                Graphics.ExecuteCommandBuffer(_cmd);

                Array.Copy(_jobs, _flight, _jobCount);
                _flightCount = _jobCount;
                _state = FlightState.Rendered;
                _flightFrame = Time.frameCount;
                _blackDone = _greyDone = _failed = false;
                Batches++;
                ClearQueue();
            }
            finally
            {
                double ms = RecordWork(t0);
                if (ms > MaxFlushMs) MaxFlushMs = ms;
            }
        }

        /// <summary>
        /// Advances an in-flight batch: requests the async read-backs one frame after drawing (avoiding a synchronous
        /// GPU flush on the draw frame), polls completion without callbacks, and recovers if a read-back never returns.
        /// Costs nothing when idle.
        /// </summary>
        internal void Poll() => PollAt(Time.frameCount);

        internal void PollAt(int frame)
        {
            if (_disposed || _state == FlightState.Idle) return;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                if (_state == FlightState.Rendered)
                {
                    if (frame <= _flightFrame) return;
                    if (_black == null || _grey == null)
                    {
                        AbandonFlight(countFailure: true);
                        return;
                    }
                    _blackReq = AsyncGPUReadback.Request(_black, 0, TextureFormat.RGBA32);
                    _greyReq = AsyncGPUReadback.Request(_grey, 0, TextureFormat.RGBA32);
                    _blackDone = _greyDone = _failed = false;
                    _hasRequests = true;
                    _flightFrame = frame;
                    _state = FlightState.Reading;
                    return;
                }

                if (_hasRequests)
                {
                    if (!_blackDone && _blackReq.done) TakeReadback(_blackReq, ref _blackPixels, ref _blackDone);
                    if (!_greyDone && _greyReq.done) TakeReadback(_greyReq, ref _greyPixels, ref _greyDone);
                }
                if (_blackDone && _greyDone) Finish();
                else if (frame - _flightFrame > ReadbackTimeoutFrames) AbandonFlight(countFailure: true);
            }
            finally
            {
                double ms = RecordWork(t0);
                if (ms > MaxPollMs) MaxPollMs = ms;
            }
        }

        internal void SimulateReadingForTest(int flightFrame)
        {
            _state = FlightState.Reading;
            _flightFrame = flightFrame;
            _blackDone = _greyDone = _failed = _hasRequests = false;
        }

        private void AbandonFlight(bool countFailure)
        {
            if (countFailure) Failures++;
            _state = FlightState.Idle;
            _flightCount = 0;
            _blackDone = _greyDone = _failed = _hasRequests = false;
            _blackReq = default;
            _greyReq = default;
        }

        private void Record(RenderTexture target, Color clear)
        {
            _cmd.SetRenderTarget(target);
            _cmd.ClearRenderTarget(false, true, clear);
            for (int j = 0; j < _jobCount; j++)
            {
                ref var job = ref _jobs[j];
                _cmd.SetViewport(new Rect(j * Tile, 0, Tile, Tile));
                // (a texture target may come out upside down on some APIs: the tile's statistics don't care)
                var globals = OffscreenCameraGlobals.Perspective(job.View, job.Projection, job.Eye, job.Near, job.Far,
                    target.width, target.height, msaaSamples: 1);
                OffscreenCameraGlobals.Apply(_cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
                for (int p = job.FirstPart; p < job.FirstPart + job.PartCount; p++)
                    _cmd.DrawMesh(_mesh, Matrix4x4.identity, _parts[p].Material, p, 0);
            }
        }

        private void ClearQueue()
        {
            _jobCount = 0;
            _vertexCount = 0;
            _indexCount = 0;
            for (int p = 0; p < _partCount; p++) _parts[p] = default;
            _partCount = 0;
        }

        private bool EnsureResources()
        {
            if (_mesh == null)
            {
                _mesh = new Mesh { name = "FFXU fire screen probe", hideFlags = HideFlags.HideAndDontSave };
                _mesh.MarkDynamic();
            }
            if (_black == null) _black = MakeTarget("FFXU fire probe (black)");
            if (_grey == null) _grey = MakeTarget("FFXU fire probe (grey)");
            return _black != null && _grey != null;
        }

        private static RenderTexture MakeTarget(string name)
        {
            // Lane B161: UNorm, matching ClassicPost's "Classic gamma (UNorm)" target so ClassicEffect's gamma-space
            // quads blend identically to the real Classic screen (no double sRGB encoding on dim flames).
            // One extra tile beyond the batch holds the untouched background reference.
            var rt = new RenderTexture((Cols + 1) * Tile, Rows * Tile, 0, GraphicsFormat.R8G8B8A8_UNorm)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                useMipMap = false,
                autoGenerateMips = false,
                filterMode = FilterMode.Point,
            };
            rt.Create();
            return rt;
        }

        private void TakeReadback(AsyncGPUReadbackRequest r, ref NativeArray<byte> into, ref bool done)
        {
            done = true;
            if (r.hasError) { _failed = true; return; }
            var data = r.GetData<byte>();
            if (!into.IsCreated || into.Length != data.Length)
            {
                if (into.IsCreated) into.Dispose();
                into = new NativeArray<byte>(data.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            into.CopyFrom(data);
        }

        private void Finish()
        {
            _state = FlightState.Idle;
            _hasRequests = false;
            _blackReq = default;
            _greyReq = default;
            if (_failed)
            {
                Failures++;
                _flightCount = 0;
                return;
            }
            var black = _blackPixels.AsReadOnlySpan();
            var grey = _greyPixels.AsReadOnlySpan();
            int stride = (Cols + 1) * Tile * 4;
            int refAt = (Tile / 2) * stride + (Cols * Tile + Tile / 2) * 4;
            float greyBg = refAt + 2 < grey.Length
                ? FireDetector.Luminance(grey[refAt], grey[refAt + 1], grey[refAt + 2]) / 255f
                : GreyClear;
            for (int j = 0; j < _flightCount; j++)
            {
                ref var job = ref _flight[j];
                var s = Analyse(black, grey, stride, j * Tile, 0, Tile, Tile, greyBg);
                s.Total = s.MeanLum * s.LitPixels / (float)(Tile * Tile) * job.ScreenArea;
                _results.Add((job.Key, job.Generation, s));
                Probes++;
            }
            _flightCount = 0;
        }

        /// <summary>Hands out the next finished probe (in the order they finished).</summary>
        internal bool TryTake(out int key, out int generation, out FireScreenSample sample)
        {
            if (_results.Count == 0)
            {
                key = 0; generation = 0; sample = default;
                return false;
            }
            int last = _results.Count - 1;
            (key, generation, sample) = _results[last];
            _results.RemoveAt(last);
            return true;
        }

        /// <summary>Forgets everything queued, in flight or finished (room change); reuses GPU buffers without growth.</summary>
        internal void Reset()
        {
            ClearQueue();
            AbandonFlight(countFailure: false);
            _results.Clear();
            _accumFrame = -1;
            _accumMs = 0;
            MaxFrameMs = 0;
            MaxFrame = 0;
            MaxEnsureMs = 0;
            MaxFlushMs = 0;
            MaxPollMs = 0;
            TotalMs = 0;
            WorkFrames = 0;
        }

        private static readonly int[] Histogram = new int[256];
        private static readonly float[] Linear = BuildLinear();

        private static float[] BuildLinear()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++)
            {
                float c = i / 255f;
                t[i] = c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
            }
            return t;
        }

        internal static float SrgbToLinear(byte v) => Linear[v];

        /// <summary>
        /// Lane B136/B161: the statistics of one tile, from its UNorm pixels drawn over black (<paramref name="black"/>)
        /// and over a mid-grey background of luminance <paramref name="greyBg"/> (<paramref name="grey"/>), both RGBA8
        /// UNorm matching ClassicPost's blend target, with <paramref name="stride"/> bytes a row. Over the grey, what
        /// still shows through gives the opacity (1 - (grey - black) / background), and a pixel that ends darker than
        /// the background is smoke.
        /// </summary>
        internal static FireScreenSample Analyse(ReadOnlySpan<byte> black, ReadOnlySpan<byte> grey, int stride,
            int x0, int y0, int w, int h, float greyBg = GreyClear)
        {
            Array.Clear(Histogram, 0, Histogram.Length);
            const float inv = 1f / 255f;
            float bg = Mathf.Max(0.02f, greyBg);
            double lumSum = 0, rSum = 0, gSum = 0, bSum = 0, opSum = 0, darkSum = 0;
            int lit = 0, covered = 0, darkened = 0, opCount = 0, greyLit = 0;
            for (int y = y0; y < y0 + h; y++)
            {
                int row = y * stride;
                for (int x = x0; x < x0 + w; x++)
                {
                    int o = row + x * 4;
                    if (o + 3 >= black.Length || o + 3 >= grey.Length) continue;
                    // Both tiles are UNorm (gamma-encoded values blended directly as in ClassicPost).
                    float lb = FireDetector.Luminance(black[o] * inv, black[o + 1] * inv, black[o + 2] * inv);
                    float lg = FireDetector.Luminance(grey[o] * inv, grey[o + 1] * inv, grey[o + 2] * inv);
                    float seen = lb;
                    bool isLit = seen >= LitThreshold;
                    bool isDark = lg <= bg - DarkThreshold * 2f;
                    // unknown where the grey tile clipped at white
                    bool opKnown = grey[o] < 254 && grey[o + 1] < 254 && grey[o + 2] < 254;
                    float opacity = opKnown ? Mathf.Clamp01(1f - (lg - lb) / bg) : 0f;
                    if (!isLit && !isDark && opacity < OpaqueThreshold) continue;
                    covered++;
                    if (opKnown) { opSum += opacity; opCount++; }
                    darkSum += Mathf.Max(0f, bg - lg) / bg;
                    if (isDark) darkened++;
                    if (isLit)
                    {
                        lit++;
                        lumSum += seen;
                        rSum += black[o] * inv; gSum += black[o + 1] * inv; bSum += black[o + 2] * inv;
                        int hi = Math.Max(black[o], Math.Max(black[o + 1], black[o + 2]));
                        int lo = Math.Min(black[o], Math.Min(black[o + 1], black[o + 2]));
                        if (seen < GreyMaxLum && hi > 0 && (hi - lo) < GreyMaxSaturation * hi) greyLit++;
                        Histogram[Mathf.Clamp(Mathf.RoundToInt(seen * 255f), 0, 255)]++;
                    }
                }
            }
            var s = new FireScreenSample { LitPixels = lit, CoveredPixels = covered };
            int area = Math.Max(1, w * h);
            s.Coverage = covered / (float)area;
            if (covered > 0)
            {
                s.Darkening = (float)(darkSum / covered);
                s.SmokeShare = darkened / (float)covered;
                s.Opacity = opCount > 0 ? (float)(opSum / opCount) : 0f;
            }
            if (lit > 0)
            {
                s.MeanLum = (float)(lumSum / lit);
                s.GreyShare = greyLit / (float)lit;
                int want = Mathf.CeilToInt(lit * 0.95f), seenCount = 0;
                for (int b = 0; b < 256; b++)
                {
                    seenCount += Histogram[b];
                    if (seenCount >= want) { s.PeakLum = b * inv; break; }
                }
                float mr = (float)(rSum / lit), mg = (float)(gSum / lit), mb = (float)(bSum / lit);
                float top = Mathf.Max(mr, Mathf.Max(mg, mb));
                if (top > 1e-4f) { s.R = mr / top; s.G = mg / top; s.B = mb / top; }
            }
            return s;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AbandonFlight(countFailure: false);
            ClearQueue();
            _results.Clear();
            _cmd.Release();
            if (_mesh != null) CoreUtils.Destroy(_mesh);
            if (_black != null) { _black.Release(); CoreUtils.Destroy(_black); }
            if (_grey != null) { _grey.Release(); CoreUtils.Destroy(_grey); }
            if (_blackPixels.IsCreated) _blackPixels.Dispose();
            if (_greyPixels.IsCreated) _greyPixels.Dispose();
            _mesh = null;
            _black = _grey = null;
        }
    }
}
