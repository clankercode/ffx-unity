#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Underwater;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>
    /// Soft screen-space outline and subtle pointer indicator for a talkable actor hovered in the field (lane B70).
    /// Reuses the shared <c>TargetOutline</c> shader; enqueues zero render passes and touches nothing when idle.
    /// </summary>
    internal sealed class TalkHoverOutline : IDisposable
    {
        private const float Width = 2.6f;
        private static readonly int MaskId = Shader.PropertyToID("_ToMask");
        private static readonly int TexelId = Shader.PropertyToID("_ToTexel");
        private static readonly int ColourId = Shader.PropertyToID("_ToColour");
        private static readonly int WarpSrcId = Shader.PropertyToID("_ToWarpSrc");
        private static readonly int WarpWobbleId = Shader.PropertyToID("_ToWarpWobble");
        private static readonly int WarpWobbleTimeId = Shader.PropertyToID("_ToWarpWobbleTime");

        private static readonly Color RemasterColour = new Color(0.52f, 0.92f, 1.0f, 0.92f);
        private static readonly Color ClassicColour = new Color(1.0f, 0.86f, 0.46f, 0.90f);

        private readonly Material? _material;
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private readonly List<Renderer> _renderers = new List<Renderer>(16);
        private Texture2D? _talkCursor;
        private bool _cursorApplied;
        private Color _colour;
        private int _hoveredSlot = -1;
        private bool _disposed;

        internal int HoveredSlot => _hoveredSlot;
        internal Color Colour => _colour;
        internal long FramesDrawn { get; private set; }
        internal static Color ColourFor(bool classic) => classic ? ClassicColour : RemasterColour;

        internal TalkHoverOutline()
        {
            var shader = Resources.Load<Shader>("TargetOutline");
            if (shader != null && shader.isSupported)
                _material = new Material(shader) { name = "FFXU field talk outline", hideFlags = HideFlags.HideAndDontSave };
            _pass = new Pass(this);
            _enqueue = Enqueue;
            RenderPipelineManager.beginCameraRendering += _enqueue;
        }

        /// <summary>
        /// Outlines the character in <paramref name="actorSlot"/>; with <paramref name="actors"/> (lanes B99, B108)
        /// also every prop/weapon it holds (through <see cref="StateView3D.GroupRenderers"/>), so the whole character
        /// lights up as one shape whichever part is hovered.
        /// </summary>
        internal void SetHover(int actorSlot, bool showTalkCursor, bool classic, IReadOnlyList<FFXU.Api.Actor>? actors = null)
        {
            if (_disposed) return;
            _renderers.Clear();
            _hoveredSlot = -1;
            if (actorSlot >= 0 && _material != null && StateView3D.Instance is { } world
                && world.GroupRenderers((ushort)actorSlot, actors, _renderers))
            {
                _hoveredSlot = actorSlot;
                _colour = ColourFor(classic);
            }
            ApplyCursor(showTalkCursor);
        }

        /// <summary>Updates the active outline's palette immediately on a live Classic/Remastered switch (F7).</summary>
        internal void SetLook(bool classic)
        {
            if (_disposed) return;
            _colour = ColourFor(classic);
        }

        internal void Clear()
        {
            if (_hoveredSlot >= 0 || _renderers.Count > 0)
            {
                _hoveredSlot = -1;
                _renderers.Clear();
            }
            ApplyCursor(false);
        }

        private void ApplyCursor(bool talk)
        {
            if (talk == _cursorApplied) return;
            _cursorApplied = talk;
            if (Application.isBatchMode) return;
            if (talk)
            {
                _talkCursor ??= BuildTalkCursor();
                if (_talkCursor != null)
                    Cursor.SetCursor(_talkCursor, new Vector2(3f, 3f), CursorMode.Auto);
            }
            else
            {
                Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            }
        }

        private static Texture2D BuildTalkCursor()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "FFXU talk cursor",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            var px = new Color32[size * size];
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 gold = new Color32(255, 214, 102, 255);
            Color32 dark = new Color32(22, 26, 36, 235);

            // Simple crisp pointer arrow (top-left) + small golden speech-dot badge beside it.
            for (int y = 0; y < size; y++)
            {
                int row = size - 1 - y; // row 0 is top of cursor
                for (int x = 0; x < size; x++)
                {
                    bool arrowFill = row >= 2 && row <= 18 && x >= 2 && x <= row && (row <= 14 || x <= 6);
                    bool arrowEdge = !arrowFill && row >= 1 && row <= 19 && x >= 1 && x <= row + 1 && (row <= 15 || x <= 7);

                    float bx = x - 21.5f, by = row - 20.5f;
                    float bd = Mathf.Sqrt(bx * bx + by * by);
                    bool badgeFill = bd <= 5.2f;
                    bool badgeEdge = !badgeFill && bd <= 6.5f;
                    bool dots = badgeFill && Mathf.Abs(by) <= 1.2f && (Mathf.Abs(bx + 2.4f) <= 1f || Mathf.Abs(bx) <= 1f || Mathf.Abs(bx - 2.4f) <= 1f);

                    if (dots) px[y * size + x] = dark;
                    else if (badgeFill) px[y * size + x] = gold;
                    else if (arrowFill) px[y * size + x] = white;
                    else if (arrowEdge || badgeEdge) px[y * size + x] = dark;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_hoveredSlot < 0 || _renderers.Count == 0 || camera == null || camera != StateView3D.ClassicCamera) return;
            camera.GetUniversalAdditionalCameraData()?.scriptableRenderer?.EnqueuePass(_pass);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            Clear();
            if (_material != null) DestroySafe(_material);
            if (_talkCursor != null) DestroySafe(_talkCursor);
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        private sealed class Pass : ScriptableRenderPass
        {
            private readonly TalkHoverOutline _owner;

            internal Pass(TalkHoverOutline owner)
            {
                _owner = owner;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 3);
                requiresIntermediateTexture = true;
            }

            private sealed class Data
            {
                public TalkHoverOutline Owner = null!;
                public TextureHandle Mask;
                public Mesh? DistortionGrid;
                public Vector4 Texel;
                public Vector4 Wobble;
                public float WobbleTime;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var o = _owner;
                if (o._hoveredSlot < 0 || o._renderers.Count == 0 || o._material == null) return;
                var resources = frame.Get<UniversalResourceData>();

                var desc = graph.GetTextureDesc(resources.activeColorTexture);
                desc.name = "FieldTalkOutlineMask";
                desc.colorFormat = GraphicsFormat.R8_UNorm;
                desc.msaaSamples = MSAASamples.None;
                desc.depthBufferBits = DepthBits.None;
                desc.clearBuffer = true;
                desc.clearColor = Color.clear;
                desc.filterMode = FilterMode.Bilinear;
                var mask = graph.CreateTexture(desc);

                using (var b = graph.AddRasterRenderPass<Data>("FieldTalkOutlineMask", out var d))
                {
                    d.Owner = o;
                    b.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    b.AllowPassCulling(false);
                    b.SetRenderFunc(static (Data data, RasterGraphContext ctx) =>
                    {
                        var own = data.Owner;
                        var mat = own._material;
                        if (mat == null) return;
                        var list = own._renderers;
                        for (int i = 0; i < list.Count; i++)
                        {
                            var r = list[i];
                            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                            int subs = r is SkinnedMeshRenderer sm && sm.sharedMesh != null ? sm.sharedMesh.subMeshCount
                                : r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null ? mf.sharedMesh.subMeshCount : 1;
                            for (int s = 0; s < subs; s++) ctx.cmd.DrawRenderer(r, mat, s, 0);
                        }
                    });
                }

                var ringMask = mask;
                var distortionGrid = EffectsRuntime.Instance?.Distortion is { Visible: true, Grid: { } g } ? g : null;
                if (distortionGrid != null)
                {
                    Vector4 wobble = Vector4.zero;
                    float wobbleTime = 0f;
                    var uw = UnderwaterRuntime.Instance;
                    if (uw != null && uw.Strength > 0.0001f)
                    {
                        var wp = uw.Params;
                        if (wp.WobbleAmplitude > 0.0001f && wp.WobbleStart <= 0f)
                        {
                            wobble = new Vector4(wp.WobbleAmplitude, wp.WobbleWaves, wp.WobbleSpeed, uw.Strength);
                            wobbleTime = (float)(uw.Clock % 1024.0);
                        }
                    }
                    var warpedDesc = desc;
                    warpedDesc.name = "FieldTalkOutlineMaskWarped";
                    var warpedMask = graph.CreateTexture(warpedDesc);
                    using (var b = graph.AddRasterRenderPass<Data>("FieldTalkOutlineWarp", out var d))
                    {
                        d.Owner = o;
                        d.Mask = mask;
                        d.DistortionGrid = distortionGrid;
                        d.Wobble = wobble;
                        d.WobbleTime = wobbleTime;
                        b.UseTexture(mask);
                        b.SetRenderAttachment(warpedMask, 0, AccessFlags.Write);
                        b.AllowGlobalStateModification(true);
                        b.SetRenderFunc(static (Data data, RasterGraphContext ctx) =>
                        {
                            var mat = data.Owner._material;
                            if (mat == null) return;
                            ctx.cmd.SetGlobalTexture(WarpSrcId, data.Mask);
                            ctx.cmd.SetGlobalVector(WarpWobbleId, data.Wobble);
                            ctx.cmd.SetGlobalFloat(WarpWobbleTimeId, data.WobbleTime);
                            ctx.cmd.DrawMesh(data.DistortionGrid!, Matrix4x4.identity, mat, 0, 5);
                        });
                    }
                    ringMask = warpedMask;
                }

                using (var b = graph.AddRasterRenderPass<Data>("FieldTalkOutlineRing", out var d))
                {
                    d.Owner = o;
                    d.Mask = ringMask;
                    float scale = Mathf.Max(1f, desc.height / 1080f);
                    d.Texel = new Vector4(1f / Math.Max(1, desc.width), 1f / Math.Max(1, desc.height), Width * scale, 0f);
                    b.UseTexture(ringMask);
                    b.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    b.AllowGlobalStateModification(true);
                    b.SetRenderFunc(static (Data data, RasterGraphContext ctx) =>
                    {
                        var own = data.Owner;
                        var mat = own._material;
                        if (mat == null) return;
                        mat.SetTexture(MaskId, (RTHandle)data.Mask);
                        mat.SetVector(TexelId, data.Texel);
                        mat.SetVector(ColourId, own._colour.linear);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, mat, 1, MeshTopology.Triangles, 3, 1);
                        own.FramesDrawn++;
                    });
                }
            }
        }
    }
}
