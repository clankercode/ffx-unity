#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B51 (<c>room-aspect</c>): fills the side strips beside a 2D painted room when the window is wider than
    /// the painting (16:9). Renders the room's enabled 2D layers alone into a tiny 16:9 capture target (so characters
    /// standing near the edge never smear into the fill) and draws an extended, blurred and darkened continuation of
    /// the edge columns at far-plane depth before transparents: 3D models stay in front and ClassicPost glow, decode,
    /// fades and filters cover the whole window.
    /// </summary>
    internal sealed class RoomSideFill : ScriptableRenderPass, IDisposable
    {
        private const int CaptureWidth = 128;
        private const int CaptureHeight = 72;
        private static readonly int LayerScaleXId = Shader.PropertyToID("_ffx_layer_scale_x");
        private static readonly int LayerWindowId = Shader.PropertyToID("_ffx_layer_window");
        private static readonly int FillTexId = Shader.PropertyToID("_RoomSideFillTex");
        private static readonly int FillBoundsId = Shader.PropertyToID("_RoomSideFillBounds");

        private readonly Material _material;
        private readonly List<Renderer> _renderers = new();
        private readonly List<Material> _materials = new();
        private bool _active, _registered;
        private float _scaleX = 1f, _bottomY = -1f, _topY = 1f;
        private Vector4 _window;

        private RoomSideFill(Material material)
        {
            _material = material;
            // After opaque 3D models (so they occlude the fill via depth) and before 2D layers/transparents/effects.
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            requiresIntermediateTexture = true;
        }

        internal static RoomSideFill? Create()
        {
            var shader = Resources.Load<Shader>("RoomSideFill");
            if (shader == null)
            {
                Debug.LogWarning("ffxu room-aspect: RoomSideFill shader is missing");
                return null;
            }
            return new RoomSideFill(CoreUtils.CreateEngineMaterial(shader));
        }

        internal void SetActive(List<Renderer> visibleLayers, float scaleX, Vector4 window, float bottomY = -1f, float topY = 1f)
        {
            _renderers.Clear();
            for (int i = 0; i < visibleLayers.Count; i++) _renderers.Add(visibleLayers[i]);
            _scaleX = scaleX;
            _window = window;
            _bottomY = bottomY;
            _topY = topY;
            _active = _renderers.Count > 0;
            SyncRegistration();
        }

        internal void SetInactive()
        {
            if (!_active && !_registered) return;
            _active = false;
            _renderers.Clear();
            SyncRegistration();
        }

        private void SyncRegistration()
        {
            if (_active && !_registered) { Looks.LookPasses.Add(this); _registered = true; }
            else if (!_active && _registered) { Looks.LookPasses.Remove(this); _registered = false; }
        }

        public void Dispose()
        {
            SetInactive();
            CoreUtils.Destroy(_material);
        }

        private sealed class CaptureData
        {
            public List<Renderer> Renderers = null!;
            public List<Material> Materials = null!;
            public float ScaleX, CaptureScaleX;
            public Vector4 Window, CaptureWindow;
        }

        private sealed class FillData
        {
            public Material Material = null!;
            public TextureHandle Capture;
            public Vector4 Bounds;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            if (!_active || _renderers.Count == 0 || _material == null) return;
            var camera = frameData.Get<UniversalCameraData>();
            if (camera.camera != StateView3D.ClassicCamera) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            var (leftX, rightX) = MapLayers.PaintingBoundsNdcFromScale(_scaleX, _window.z);
            bool horiz = _scaleX < 1f - 1e-4f && (leftX > -1f || rightX < 1f);
            bool vert = _bottomY > -1f + 1e-4f || _topY < 1f - 1e-4f;
            if (!horiz && !vert) return;

            var captureDesc = new TextureDesc(CaptureWidth, CaptureHeight)
            {
                name = "FFX room side fill capture",
                colorFormat = GraphicsFormat.R8G8B8A8_UNorm,
                depthBufferBits = DepthBits.None,
                msaaSamples = MSAASamples.None,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = true,
                clearColor = camera.backgroundColor
            };
            var captureColor = graph.CreateTexture(captureDesc);

            var depthDesc = new TextureDesc(CaptureWidth, CaptureHeight)
            {
                name = "FFX room side fill depth",
                depthBufferBits = DepthBits.Depth16,
                msaaSamples = MSAASamples.None,
                clearBuffer = true
            };
            var captureDepth = graph.CreateTexture(depthDesc);

            using (var builder = graph.AddRasterRenderPass<CaptureData>("FFX room side fill capture", out var data))
            {
                data.Renderers = _renderers;
                data.Materials = _materials;
                data.ScaleX = _scaleX;
                data.Window = _window;
                // Hor+ side fill captures the full 16:9 width at screen vertical framing (B51);
                // Vert- top/bottom fill captures the full painting height at screen horizontal framing (B11).
                data.CaptureScaleX = horiz ? 1f : _scaleX;
                data.CaptureWindow = horiz ? new Vector4(_window.x, _window.y, 0f, _window.w) : new Vector4(0f, 1f, _window.z, 0f);
                builder.SetRenderAttachment(captureColor, 0, AccessFlags.WriteAll);
                builder.SetRenderAttachmentDepth(captureDepth, AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (CaptureData d, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalFloat(LayerScaleXId, d.CaptureScaleX);
                    ctx.cmd.SetGlobalVector(LayerWindowId, d.CaptureWindow);
                    for (int i = 0; i < d.Renderers.Count; i++)
                    {
                        var r = d.Renderers[i];
                        if (r == null || !r.enabled) continue;
                        d.Materials.Clear();
                        r.GetSharedMaterials(d.Materials);
                        for (int sub = 0; sub < d.Materials.Count; sub++)
                            if (d.Materials[sub] != null) ctx.cmd.DrawRenderer(r, d.Materials[sub], sub, 0);
                    }
                    ctx.cmd.SetGlobalFloat(LayerScaleXId, d.ScaleX);
                    ctx.cmd.SetGlobalVector(LayerWindowId, d.Window);
                });
            }

            using (var builder = graph.AddRasterRenderPass<FillData>("FFX room side fill", out var data))
            {
                data.Material = _material;
                data.Capture = captureColor;
                data.Bounds = new Vector4(horiz ? leftX : -2f, horiz ? rightX : 2f, vert ? _bottomY : -2f, vert ? _topY : 2f);
                builder.UseTexture(captureColor);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid())
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (FillData d, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(FillTexId, d.Capture);
                    ctx.cmd.SetGlobalVector(FillBoundsId, d.Bounds);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3, 1);
                });
            }
        }
    }
}
