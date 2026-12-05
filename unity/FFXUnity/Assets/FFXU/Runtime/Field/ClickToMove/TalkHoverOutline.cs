#nullable enable
using System;
using System.Collections.Generic;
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

        internal TalkHoverOutline()
        {
            var shader = Resources.Load<Shader>("TargetOutline");
            if (shader != null && shader.isSupported)
                _material = new Material(shader) { name = "FFXU field talk outline", hideFlags = HideFlags.HideAndDontSave };
            _pass = new Pass(this);
            _enqueue = Enqueue;
            RenderPipelineManager.beginCameraRendering += _enqueue;
        }

        internal void SetHover(int actorSlot, bool showTalkCursor, bool classic)
        {
            if (_disposed) return;
            _renderers.Clear();
            _hoveredSlot = -1;
            if (actorSlot >= 0 && _material != null && StateView3D.Instance is { } world
                && world.Renderers((ushort)actorSlot, _renderers))
            {
                _hoveredSlot = actorSlot;
                _colour = classic ? ClassicColour : RemasterColour;
            }
            ApplyCursor(showTalkCursor);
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
                public int Width, Height;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                if (_owner._hoveredSlot < 0 || _owner._renderers.Count == 0 || _owner._material == null) return;
                var resources = frame.Get<UniversalResourceData>();
                var camera = frame.Get<UniversalCameraData>();
                if (resources.isActiveTargetBackBuffer) return;

                var colorDesc = graph.GetTextureDesc(resources.activeColorTexture);
                var maskDesc = new TextureDesc(colorDesc.width, colorDesc.height)
                {
                    name = "FieldTalkOutlineMask",
                    colorFormat = GraphicsFormat.R8_UNorm,
                    msaaSamples = MSAASamples.None,
                    clearBuffer = true,
                    clearColor = Color.clear,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                var mask = graph.CreateTexture(maskDesc);

                using (var b = graph.AddRasterRenderPass<Data>("FieldTalkOutlineMask", out var d))
                {
                    d.Owner = _owner;
                    b.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    b.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                    b.AllowPassCulling(false);
                    b.SetRenderFunc((Data data, RasterGraphContext ctx) =>
                    {
                        var cmd = ctx.cmd;
                        var mat = data.Owner._material;
                        if (mat == null) return;
                        var list = data.Owner._renderers;
                        for (int i = 0; i < list.Count; i++)
                        {
                            var r = list[i];
                            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                            int subs = r is SkinnedMeshRenderer sm && sm.sharedMesh != null ? sm.sharedMesh.subMeshCount
                                : r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null ? mf.sharedMesh.subMeshCount : 1;
                            for (int s = 0; s < subs; s++) cmd.DrawRenderer(r, mat, s, 0);
                        }
                    });
                }

                using (var b = graph.AddRasterRenderPass<Data>("FieldTalkOutlineRing", out var d))
                {
                    d.Owner = _owner;
                    d.Mask = mask;
                    d.Width = colorDesc.width;
                    d.Height = colorDesc.height;
                    b.UseTexture(mask, AccessFlags.Read);
                    b.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    b.AllowPassCulling(false);
                    b.SetRenderFunc((Data data, RasterGraphContext ctx) =>
                    {
                        var mat = data.Owner._material;
                        if (mat == null) return;
                        float scale = Mathf.Max(1f, data.Height / 1080f) * Width;
                        mat.SetTexture(MaskId, data.Mask);
                        mat.SetVector(TexelId, new Vector4(scale / Mathf.Max(1, data.Width), scale / Mathf.Max(1, data.Height), 0, 0));
                        mat.SetColor(ColourId, data.Owner._colour);
                        CoreUtils.DrawFullScreen(ctx.cmd, mat, null, 1);
                    });
                }
            }
        }
    }
}
