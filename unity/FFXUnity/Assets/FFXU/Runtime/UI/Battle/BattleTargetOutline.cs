#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXU.Api;
using FFXU.Runtime.Looks.Underwater;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28 / B85: while the game picks a target, the battlers it aims at (warm for a foe's side, cool for the
    /// party's) and the battler under the mouse (distinct bright highlight) are outlined on the world's camera.
    /// <para>Lane B85 (part 4): the mask pass renders each battler's own materials through their <c>TargetMask</c> pass
    /// (<c>ClassicSurface.hlsl</c>) with hardware depth test against the scene's depth attachment, so outlines follow
    /// cloth displacement (<see cref="Effects.ClothView"/>), respect <see cref="HiddenParts"/> (<c>_AlphaThreshold</c>)
    /// and alpha-tested hair/fur cards, and clip behind water, ground and foreground bodies. When the R8 underwater
    /// wobble (<see cref="UnderwaterRuntime"/>) is active, the ring samples the mask with the exact same wobble bend so
    /// the outline stays locked to the wobbled picture.</para>
    /// <para>Lane B85 (part 1): a companion quarter-resolution <c>TargetId</c> pass draws every pickable battler's index
    /// (<c>actor + 1</c>) into an <c>R8_UNorm</c> target using the same vertex/cloth/alpha/scene-depth path, read back
    /// asynchronously one frame late (<see cref="TryPickAt"/>) so mouse picking matches drawn pixels rather than screen
    /// bounding boxes. Nothing is enqueued while no target is picked. <c>--no-target-outline</c> turns both off.</para>
    /// </summary>
    internal sealed class BattleTargetOutline : IDisposable
    {
        internal static readonly bool Off = GameSettings.Flag("no-target-outline");
        /// <summary>For A/B cost benchmarks: temporarily disables both outline and ID passes.</summary>
        internal static bool BenchmarkOff;
        /// <summary>The ring: warm (a foe's side), cool (the party's), and the distinct hover highlight.</summary>
        internal static readonly Color Warm = new(1f, .62f, .28f, .95f), Cool = new(.45f, .85f, 1f, .95f);
        internal static readonly Color HoverColour = new(1f, .98f, .88f, .95f), HoverFill = new(1f, .98f, .90f, .025f);
        private const float Width = 3.2f;

        private static readonly int MaskId = Shader.PropertyToID("_ToMask"),
            TexelId = Shader.PropertyToID("_ToTexel"),
            ColourId = Shader.PropertyToID("_ToColour"),
            HoverColourId = Shader.PropertyToID("_ToHoverColour"),
            HoverFillId = Shader.PropertyToID("_ToHoverFill"),
            WobbleId = Shader.PropertyToID("_ToWobble"),
            WobbleTimeId = Shader.PropertyToID("_ToWobbleTime"),
            WarpSrcId = Shader.PropertyToID("_ToWarpSrc"),
            WarpWobbleId = Shader.PropertyToID("_ToWarpWobble"),
            WarpWobbleTimeId = Shader.PropertyToID("_ToWarpWobbleTime"),
            MaskValueId = Shader.PropertyToID("_ffx_target_mask_value"),
            SceneDepthId = Shader.PropertyToID("_ffx_target_scene_depth"),
            IdScaleId = Shader.PropertyToID("_ffx_target_id_scale");

        internal const string MaskPassName = "TargetMask";
        internal const string IdPassName = "TargetId";

        private struct DrawEntry
        {
            public Renderer Renderer;
            public Vector4 MaskValue;
        }

        private readonly Material? _material;
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private readonly Action<AsyncGPUReadbackRequest> _onReadback;
        private readonly List<Renderer> _scratch = new();
        private readonly List<DrawEntry> _entries = new();
        private readonly List<DrawEntry> _pickEntries = new();
        private readonly List<Material> _materials = new();
        private readonly Dictionary<Shader, (int Mask, int Id)> _shaderPasses = new();
        private Color _colour;
        private int _aimed;
        private int _pickCount;
        private bool _hasHover;
        private bool _disposed;

        // Quarter-res R8_UNorm ID render target + async readback buffer (one frame late, zero per-frame alloc)
        private RenderTexture? _idRt;
        private RTHandle? _idHandle;
        private byte[] _idPixels = Array.Empty<byte>();
        private int _idWidth, _idHeight;
        private bool _idValid, _readbackInFlight, _hasCamPose;
        private int _idReads, _idGeneration, _inFlightGeneration;
        private Vector3 _lastCamPos, _lastCamFwd;
        private Vector4 _lastWobble;
        private float _lastWobbleTime;

        /// <summary>Whether <see cref="AsyncGPUReadback"/> returns top-down rows on this graphics API.</summary>
        internal static bool IdBufferTopDown = SystemInfo.graphicsUVStartsAtTop;

        internal static long Ticks;
        internal static bool Measure;
        /// <summary>For the checks: the battlers outlined in the last frame drawn, and the frames drawn.</summary>
        internal int Outlined { get; private set; }
        internal long FramesDrawn { get; private set; }
        internal Color Colour => _colour;
        internal bool HasIdBuffer => _idValid && _idWidth > 0 && _idHeight > 0;
        internal int IdReads => _idReads;
        internal int IdWidth => _idWidth;
        internal int IdHeight => _idHeight;

        internal BattleTargetOutline()
        {
            var shader = Resources.Load<Shader>("TargetOutline");
            if (shader != null && shader.isSupported) _material = new Material(shader) { name = "FFXU target outline", hideFlags = HideFlags.HideAndDontSave };
            _pass = new Pass(this);
            _enqueue = Enqueue;
            _onReadback = OnReadback;
            RenderPipelineManager.beginCameraRendering += _enqueue;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            Clear();
            ReleaseIdTarget();
            _shaderPasses.Clear();
            if (_material == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_material);
            else UnityEngine.Object.DestroyImmediate(_material);
        }

        private void ReleaseIdTarget()
        {
            _idHandle?.Release();
            _idHandle = null;
            if (_idRt != null)
            {
                _idRt.Release();
                if (Application.isPlaying) UnityEngine.Object.Destroy(_idRt);
                else UnityEngine.Object.DestroyImmediate(_idRt);
                _idRt = null;
            }
            _idValid = false;
            _idGeneration++;
            _idWidth = _idHeight = 0;
        }

        private bool EnsureIdTarget(int width, int height)
        {
            if (_idRt != null && _idRt.width == width && _idRt.height == height && _idHandle != null) return true;
            ReleaseIdTarget();
            _idRt = new RenderTexture(width, height, 0, GraphicsFormat.R8_UNorm)
            {
                name = "FFXU target id",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (!_idRt.Create()) { ReleaseIdTarget(); return false; }
            _idHandle = RTHandles.Alloc(_idRt);
            return true;
        }

        /// <summary>Nothing outlined and any stale ID buffer cleared (target closed or Esc menu covers battle).</summary>
        internal void Clear()
        {
            _entries.Clear();
            _pickEntries.Clear();
            _scratch.Clear();
            _aimed = 0;
            _pickCount = 0;
            _hasHover = false;
            Outlined = 0;
            _idValid = false;
            _idGeneration++;
            _hasCamPose = false;
        }

        /// <summary>
        /// The colour for an aim: a foe's side is warm, the party's cool. <paramref name="side"/> is the game's target
        /// side (1 the monsters), the colour the command's intent as the player reads it.
        /// </summary>
        internal static Color ColourFor(int side) => side == 1 ? Warm : Cool;

        /// <summary>
        /// Each frame: the battlers the game aims at (<paramref name="mask"/>), <paramref name="hovered"/> (the one
        /// under the mouse or hovered in a list/bar, -1 none), and optionally all pickable actors
        /// (<paramref name="pickActors"/>) for the quarter-res ID picking pass. Nothing is drawn when
        /// <paramref name="open"/> is false.
        /// </summary>
        internal void Update(Snapshot s, bool open, int side, uint mask, int hovered, IReadOnlyList<int>? pickActors = null)
        {
            long start = Measure ? Stopwatch.GetTimestamp() : 0;
            _entries.Clear();
            _pickEntries.Clear();
            _scratch.Clear();
            _aimed = 0;
            _pickCount = 0;
            _hasHover = false;
            Outlined = 0;
            if (!open)
            {
                if (_idValid || _readbackInFlight || _hasCamPose)
                {
                    _idValid = false;
                    _idGeneration++;
                    _hasCamPose = false;
                }
                if (Measure) Ticks += Stopwatch.GetTimestamp() - start;
                return;
            }
            if (!Off && !BenchmarkOff && !_disposed && _material != null && StateView3D.Instance is { } world)
            {
                _colour = ColourFor(side);
                for (int i = 0; i < 32; i++)
                {
                    bool isAimed = (mask & (1u << i)) != 0;
                    // Aimed targets keep their aimed ring (warm/cool) even while the mouse stays over them ready for a confirming second click.
                    bool isHovered = i == hovered && !isAimed;
                    if (!isAimed && !isHovered) continue;
                    if (BattleHudView.ActorOf(s, i) is not { } a) continue;
                    _scratch.Clear();
                    if (!world.GroupRenderers(a.Slot, s.Actors, _scratch)) continue;
                    var value = new Vector4(isAimed ? 1f : 0f, isHovered ? 1f : 0f, 0f, 1f);
                    for (int r = 0; r < _scratch.Count; r++)
                        _entries.Add(new DrawEntry { Renderer = _scratch[r], MaskValue = value });
                    _aimed++;
                    _hasHover |= isHovered;
                }
                if (pickActors != null)
                {
                    for (int p = 0; p < pickActors.Count; p++)
                    {
                        int actor = pickActors[p];
                        if ((uint)actor >= 32) continue;
                        if (BattleHudView.ActorOf(s, actor) is not { } a) continue;
                        _scratch.Clear();
                        if (!world.GroupRenderers(a.Slot, s.Actors, _scratch)) continue;
                        var value = new Vector4((actor + 1) / 255f, 0f, 0f, 1f);
                        for (int r = 0; r < _scratch.Count; r++)
                            _pickEntries.Add(new DrawEntry { Renderer = _scratch[r], MaskValue = value });
                        _pickCount++;
                    }
                }
            }
            Outlined = _aimed;
            if (Measure) Ticks += Stopwatch.GetTimestamp() - start;
        }

        private void OnReadback(AsyncGPUReadbackRequest req)
        {
            _readbackInFlight = false;
            if (_disposed || req.hasError || req.width <= 0 || req.height <= 0) return;
            if (_inFlightGeneration != _idGeneration || (_pickCount == 0 && _aimed == 0)) { _idValid = false; return; }
            var data = req.GetData<byte>();
            if (!data.IsCreated || data.Length != req.width * req.height) return;
            if (_idPixels.Length != data.Length) _idPixels = new byte[data.Length];
            data.CopyTo(_idPixels);
            _idWidth = req.width;
            _idHeight = req.height;
            _idValid = true;
            _idReads++;
        }

        /// <summary>
        /// Picks the battler drawn at <paramref name="pointerBottomLeft"/> (Unity <c>Mouse.current.position</c>,
        /// bottom-left pixel origin) from the latest quarter-res ID buffer, accounting for active R8 underwater wobble.
        /// Returns false only when no valid ID buffer has arrived yet; when true, <paramref name="actor"/> is -1 if
        /// empty sky/ground/water is under the pointer.
        /// </summary>
        internal bool TryPickAt(Vector2 pointerBottomLeft, int screenW, int screenH, out int actor)
        {
            actor = -1;
            if (!HasIdBuffer || screenW <= 0 || screenH <= 0) return false;
            actor = SampleIdBuffer(_idPixels, _idWidth, _idHeight, pointerBottomLeft, screenW, screenH,
                IdBufferTopDown, _lastWobble, _lastWobbleTime);
            return true;
        }

        /// <summary>Pure testable lookup into an <c>R8_UNorm</c> ID buffer (<c>actor + 1</c>, 0 = empty).</summary>
        internal static int SampleIdBuffer(byte[] pixels, int idW, int idH, Vector2 pointerBottomLeft,
            int screenW, int screenH, bool topDownBuffer, Vector4 wobble, float wobbleTime)
        {
            if (pixels == null || idW <= 0 || idH <= 0 || pixels.Length < idW * idH || screenW <= 0 || screenH <= 0)
                return -1;
            // Match UnderwaterLook.shader's SV_POSITION pixel coordinate space: top-down on Vulkan/D3D, bottom-up on GL.
            float px = pointerBottomLeft.x;
            float py = topDownBuffer ? (screenH - pointerBottomLeft.y) : pointerBottomLeft.y;
            if (wobble.w > 0.0001f && wobble.x > 0.0001f)
            {
                float t = wobbleTime * wobble.z;
                float k = 6.2831853f * wobble.y / screenH;
                float bx = Mathf.Sin(py * k + t) + 0.5f * Mathf.Sin(py * k * 2.3f - t * 1.3f);
                float by = Mathf.Sin(px * k * 0.8f + t * 0.9f) + 0.5f * Mathf.Sin(px * k * 1.9f + t * 1.7f);
                float amp = wobble.x * screenH * wobble.w;
                px = Mathf.Clamp(px + bx * amp, 0.5f, screenW - 0.5f);
                py = Mathf.Clamp(py + by * amp, 0.5f, screenH - 0.5f);
            }
            int ix = Mathf.Clamp((int)(px * idW / screenW), 0, idW - 1);
            int iy = Mathf.Clamp((int)(py * idH / screenH), 0, idH - 1);
            byte raw = pixels[iy * idW + ix];
            return raw == 0 ? -1 : raw - 1;
        }

        /// <summary>
        /// For live checks: finds a drawn pixel of <paramref name="actor"/> in the latest ID buffer (returning a panel
        /// point with top-left origin, plus pixel count). Picks the pixel closest to the actor's drawn centroid so it
        /// lands squarely on the body even for hollow/curved shapes.
        /// </summary>
        internal bool TryFindPanelPoint(int actor, Rect panel, out Vector2 panelPoint, out int pixelCount)
        {
            panelPoint = default;
            pixelCount = 0;
            if (!HasIdBuffer || (uint)actor >= 32) return false;
            byte want = (byte)(actor + 1);
            long sumX = 0, sumY = 0;
            int count = 0;
            int w = _idWidth, h = _idHeight;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (_idPixels[row + x] != want) continue;
                    sumX += x; sumY += y; count++;
                }
            }
            pixelCount = count;
            if (count == 0) return false;
            float cx = (float)sumX / count;
            float cy = (float)sumY / count;
            int bestX = -1, bestY = -1;
            float bestD2 = float.MaxValue;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (_idPixels[row + x] != want) continue;
                    float dx = x - cx, dy = y - cy;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < bestD2) { bestD2 = d2; bestX = x; bestY = y; }
                }
            }
            if (bestX < 0) return false;
            float u = (bestX + 0.5f) / w;
            float vTopDown = IdBufferTopDown ? (bestY + 0.5f) / h : 1f - (bestY + 0.5f) / h;
            panelPoint = new Vector2(u * panel.width, vTopDown * panel.height);
            return true;
        }

        private (int Mask, int Id) PassesFor(Material mat)
        {
            var shader = mat.shader;
            if (shader == null) return (-1, -1);
            if (_shaderPasses.TryGetValue(shader, out var cached)) return cached;
            cached = (mat.FindPass(MaskPassName), mat.FindPass(IdPassName));
            _shaderPasses[shader] = cached;
            return cached;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if ((_aimed == 0 && _pickCount == 0) || camera == null || camera != StateView3D.ClassicCamera) return;
            // lane B124 review: under MSAA the ID pass reads URP's resolved _CameraDepthTexture, which the pipeline no
            // longer copies by default (only Remastered water or SSAO ask for it): ask for it whenever that read happens
            _pass.ConfigureInput(_pickCount > 0 && Looks.AntiAliasing.AntiAliasingRuntime.MsaaSamples > 1
                ? ScriptableRenderPassInput.Depth : ScriptableRenderPassInput.None);
            camera.GetUniversalAdditionalCameraData()?.scriptableRenderer?.EnqueuePass(_pass);
        }

        private sealed class Pass : ScriptableRenderPass
        {
            private readonly BattleTargetOutline _owner;
            internal Pass(BattleTargetOutline owner)
            {
                _owner = owner;
                // after the world and its effects, before the post (so the classic look's grading takes the ring too)
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 3);
                requiresIntermediateTexture = true;
            }
            private sealed class Data
            {
                public BattleTargetOutline Owner = null!;
                public TextureHandle Mask;
                public TextureHandle SceneDepth;
                public Mesh? DistortionGrid;
                public Vector4 Texel;
                public Vector4 Wobble;
                public Vector4 IdScale;
                public float WobbleTime;
                public bool HasDepth;
                public bool UseSceneDepth;
            }
            private sealed class ReadbackData
            {
                public BattleTargetOutline Owner = null!;
                public TextureHandle IdTex;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var o = _owner;
                if (o._material == null || (o._aimed == 0 && o._pickCount == 0)) return;
                var resources = data.Get<UniversalResourceData>();
                var depth = resources.activeDepthTexture;
                bool hasDepth = depth.IsValid();
                var colorDesc = graph.GetTextureDesc(resources.activeColorTexture);

                var uw = UnderwaterRuntime.Instance;
                Vector4 wobble = Vector4.zero;
                float wobbleTime = 0f;
                // Lane B93: only full-screen wobble (WobbleAmplitude > 0 && WobbleStart <= 0, i.e. R8 preset) bends fighters.
                if (uw != null && uw.Strength > 0.0001f)
                {
                    var wp = uw.Params;
                    if (wp.WobbleAmplitude > 0.0001f && wp.WobbleStart <= 0f)
                    {
                        wobble = new Vector4(wp.WobbleAmplitude, wp.WobbleWaves, wp.WobbleSpeed, uw.Strength);
                        wobbleTime = (float)(uw.Clock % 1024.0);
                    }
                }
                var distortionGrid = Effects.EffectsRuntime.Instance?.Distortion is { Visible: true, Grid: { } g } ? g : null;
                o._lastWobble = distortionGrid != null ? Vector4.zero : wobble;
                o._lastWobbleTime = distortionGrid != null ? 0f : wobbleTime;

                if (StateView3D.ClassicCamera is { } cam)
                {
                    var t = cam.transform;
                    var pos = t.position;
                    var fwd = t.forward;
                    bool cut = GameHost.Instance?.View.Cut == true
                        || (o._hasCamPose && ((pos - o._lastCamPos).sqrMagnitude > 100f || Vector3.Dot(fwd, o._lastCamFwd) < 0.85f));
                    if (cut)
                    {
                        o._idValid = false;
                        o._idGeneration++;
                    }
                    o._lastCamPos = pos;
                    o._lastCamFwd = fwd;
                    o._hasCamPose = true;
                }

                if (o._aimed > 0)
                {
                    var desc = hasDepth ? graph.GetTextureDesc(depth) : colorDesc;
                    desc.name = "FFXU target mask";
                    desc.colorFormat = GraphicsFormat.R8G8_UNorm;
                    desc.bindTextureMS = false;
                    desc.depthBufferBits = DepthBits.None;
                    desc.clearBuffer = true;
                    desc.clearColor = Color.clear;
                    desc.filterMode = FilterMode.Bilinear;
                    var mask = graph.CreateTexture(desc);
                    using (var builder = graph.AddRasterRenderPass<Data>("FFXU target mask", out var pass))
                    {
                        pass.Owner = o;
                        pass.HasDepth = hasDepth;
                        builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                        if (hasDepth) builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                        builder.AllowGlobalStateModification(true);
                        builder.AllowPassCulling(false);
                        builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                        {
                            var own = p.Owner;
                            var mats = own._materials;
                            var lastVal = new Vector4(-1f, -1f, -1f, -1f);
                            int fallbackPass = p.HasDepth ? 3 : 0;
                            for (int i = 0; i < own._entries.Count; i++)
                            {
                                var entry = own._entries[i];
                                var r = entry.Renderer;
                                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                                if (entry.MaskValue != lastVal)
                                {
                                    lastVal = entry.MaskValue;
                                    ctx.cmd.SetGlobalVector(MaskValueId, lastVal);
                                }
                                mats.Clear();
                                r.GetSharedMaterials(mats);
                                int subs = SubmeshCount(r, mats.Count);
                                for (int k = 0; k < subs; k++)
                                {
                                    var mat = k < mats.Count ? mats[k] : null;
                                    int passIdx = mat != null ? own.PassesFor(mat).Mask : -1;
                                    if (passIdx >= 0) ctx.cmd.DrawRenderer(r, mat!, k, passIdx);
                                    else ctx.cmd.DrawRenderer(r, own._material!, k, fallbackPass);
                                }
                            }
                        });
                    }
                    var ringMask = mask;
                    var ringWobble = wobble;
                    float ringWobbleTime = wobbleTime;
                    if (distortionGrid != null)
                    {
                        var warpedDesc = desc;
                        warpedDesc.name = "FFXU target mask warped";
                        warpedDesc.msaaSamples = MSAASamples.None;
                        warpedDesc.clearBuffer = true;
                        warpedDesc.clearColor = Color.clear;
                        var warpedMask = graph.CreateTexture(warpedDesc);
                        using (var builder = graph.AddRasterRenderPass<Data>("FFXU target mask warp", out var pass))
                        {
                            pass.Owner = o;
                            pass.Mask = mask;
                            pass.DistortionGrid = distortionGrid;
                            pass.Wobble = wobble;
                            pass.WobbleTime = wobbleTime;
                            builder.SetRenderAttachment(warpedMask, 0, AccessFlags.Write);
                            builder.UseTexture(mask);
                            builder.AllowGlobalStateModification(true);
                            builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                            {
                                ctx.cmd.SetGlobalTexture(WarpSrcId, p.Mask);
                                ctx.cmd.SetGlobalVector(WarpWobbleId, p.Wobble);
                                ctx.cmd.SetGlobalFloat(WarpWobbleTimeId, p.WobbleTime);
                                ctx.cmd.DrawMesh(p.DistortionGrid!, Matrix4x4.identity, p.Owner._material!, 0, 5);
                            });
                        }
                        ringMask = warpedMask;
                        ringWobble = Vector4.zero;
                        ringWobbleTime = 0f;
                    }
                    using (var builder = graph.AddRasterRenderPass<Data>("FFXU target outline", out var pass))
                    {
                        pass.Owner = o;
                        pass.Mask = ringMask;
                        float scale = Mathf.Max(1f, colorDesc.height / 1080f);
                        pass.Texel = new Vector4(1f / Math.Max(1, desc.width), 1f / Math.Max(1, desc.height), Width * scale, 0);
                        pass.Wobble = ringWobble;
                        pass.WobbleTime = ringWobbleTime;
                        builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                        builder.UseTexture(ringMask);
                        builder.AllowGlobalStateModification(true);
                        builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                        {
                            var own = p.Owner;
                            var m = own._material!;
                            m.SetTexture(MaskId, (RTHandle)p.Mask);
                            m.SetVector(TexelId, p.Texel);
                            m.SetVector(ColourId, own._colour.linear);
                            m.SetVector(HoverColourId, own._hasHover ? (Vector4)HoverColour.linear : Vector4.zero);
                            m.SetVector(HoverFillId, own._hasHover ? (Vector4)HoverFill.linear : Vector4.zero);
                            m.SetVector(WobbleId, p.Wobble);
                            m.SetFloat(WobbleTimeId, p.WobbleTime);
                            ctx.cmd.DrawProcedural(Matrix4x4.identity, m, 2, MeshTopology.Triangles, 3, 1);
                            own.FramesDrawn++;
                        });
                    }
                }

                // Quarter-res ID pass for exact drawn-pixel picking (read back asynchronously one frame late).
                if (o._pickCount > 0 && !o._readbackInFlight)
                {
                    int idW = Mathf.Clamp(colorDesc.width / 4, 64, 512);
                    int idH = Mathf.Clamp(colorDesc.height / 4, 36, 512);
                    if (o.EnsureIdTarget(idW, idH) && o._idHandle != null)
                    {
                        var idTex = graph.ImportTexture(o._idHandle);
                        var idDepthDesc = new TextureDesc(idW, idH)
                        {
                            name = "FFXU target id depth",
                            depthBufferBits = DepthBits.Depth16,
                            clearBuffer = true,
                            msaaSamples = MSAASamples.None,
                        };
                        var idDepth = graph.CreateTexture(idDepthDesc);

                        TextureHandle sceneDepth = depth;
                        bool useSceneDepth = false;
                        Vector4 idScale = Vector4.zero;
                        if (sceneDepth.IsValid())
                        {
                            var sdDesc = graph.GetTextureDesc(sceneDepth);
                            if (sdDesc.msaaSamples != MSAASamples.None && resources.cameraDepthTexture.IsValid())
                            {
                                sceneDepth = resources.cameraDepthTexture;
                                sdDesc = graph.GetTextureDesc(sceneDepth);
                            }
                            if (sdDesc.msaaSamples == MSAASamples.None && sdDesc.width > 0 && sdDesc.height > 0)
                            {
                                useSceneDepth = true;
                                idScale = new Vector4((float)sdDesc.width / idW, (float)sdDesc.height / idH,
                                    sdDesc.width - 1, sdDesc.height - 1);
                            }
                        }

                        var idRenderTarget = idTex;
                        if (distortionGrid != null)
                        {
                            var rawIdDesc = new TextureDesc(idW, idH)
                            {
                                name = "FFXU target id raw",
                                colorFormat = GraphicsFormat.R8_UNorm,
                                depthBufferBits = DepthBits.None,
                                clearBuffer = true,
                                clearColor = Color.clear,
                                filterMode = FilterMode.Point,
                                msaaSamples = MSAASamples.None,
                            };
                            idRenderTarget = graph.CreateTexture(rawIdDesc);
                        }

                        using (var builder = graph.AddRasterRenderPass<Data>("FFXU target id", out var pass))
                        {
                            pass.Owner = o;
                            pass.SceneDepth = sceneDepth;
                            pass.UseSceneDepth = useSceneDepth;
                            pass.IdScale = idScale;
                            builder.SetRenderAttachment(idRenderTarget, 0, AccessFlags.Write);
                            builder.SetRenderAttachmentDepth(idDepth, AccessFlags.ReadWrite);
                            if (useSceneDepth) builder.UseTexture(sceneDepth, AccessFlags.Read);
                            builder.AllowGlobalStateModification(true);
                            builder.AllowPassCulling(false);
                            builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                            {
                                ctx.cmd.ClearRenderTarget(true, true, Color.clear);
                                if (p.UseSceneDepth) ctx.cmd.SetGlobalTexture(SceneDepthId, p.SceneDepth);
                                ctx.cmd.SetGlobalVector(IdScaleId, p.IdScale);
                                var own = p.Owner;
                                var mats = own._materials;
                                var lastVal = new Vector4(-1f, -1f, -1f, -1f);
                                for (int i = 0; i < own._pickEntries.Count; i++)
                                {
                                    var entry = own._pickEntries[i];
                                    var r = entry.Renderer;
                                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                                    if (entry.MaskValue != lastVal)
                                    {
                                        lastVal = entry.MaskValue;
                                        ctx.cmd.SetGlobalVector(MaskValueId, lastVal);
                                    }
                                    mats.Clear();
                                    r.GetSharedMaterials(mats);
                                    int subs = SubmeshCount(r, mats.Count);
                                    for (int k = 0; k < subs; k++)
                                    {
                                        var mat = k < mats.Count ? mats[k] : null;
                                        int passIdx = mat != null ? own.PassesFor(mat).Id : -1;
                                        if (passIdx >= 0) ctx.cmd.DrawRenderer(r, mat!, k, passIdx);
                                        else ctx.cmd.DrawRenderer(r, own._material!, k, 4);
                                    }
                                }
                            });
                        }

                        if (distortionGrid != null)
                        {
                            using (var builder = graph.AddRasterRenderPass<Data>("FFXU target id warp", out var pass))
                            {
                                pass.Owner = o;
                                pass.Mask = idRenderTarget;
                                pass.DistortionGrid = distortionGrid;
                                pass.Wobble = wobble;
                                pass.WobbleTime = wobbleTime;
                                builder.SetRenderAttachment(idTex, 0, AccessFlags.Write);
                                builder.UseTexture(idRenderTarget);
                                builder.AllowGlobalStateModification(true);
                                builder.AllowPassCulling(false);
                                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                                {
                                    ctx.cmd.ClearRenderTarget(false, true, Color.clear);
                                    ctx.cmd.SetGlobalTexture(WarpSrcId, p.Mask);
                                    ctx.cmd.SetGlobalVector(WarpWobbleId, p.Wobble);
                                    ctx.cmd.SetGlobalFloat(WarpWobbleTimeId, p.WobbleTime);
                                    ctx.cmd.DrawMesh(p.DistortionGrid!, Matrix4x4.identity, p.Owner._material!, 0, 6);
                                });
                            }
                        }

                        using (var builder = graph.AddUnsafePass<ReadbackData>("FFXU target id readback", out var pass))
                        {
                            pass.Owner = o;
                            pass.IdTex = idTex;
                            builder.UseTexture(idTex, AccessFlags.Read);
                            builder.AllowPassCulling(false);
                            builder.SetRenderFunc(static (ReadbackData p, UnsafeGraphContext ctx) =>
                            {
                                var own = p.Owner;
                                if (own._readbackInFlight || own._disposed || own._idRt == null) return;
                                own._readbackInFlight = true;
                                own._inFlightGeneration = own._idGeneration;
                                var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                                cmd.RequestAsyncReadback(own._idRt, 0, GraphicsFormat.R8_UNorm, own._onReadback);
                            });
                        }
                    }
                }
            }

            private static int SubmeshCount(Renderer r, int fallback) =>
                r is SkinnedMeshRenderer skin && skin.sharedMesh != null ? skin.sharedMesh.subMeshCount
                : r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh != null ? f.sharedMesh.subMeshCount : fallback;
        }
    }
}
