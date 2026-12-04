using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Effects
{
    internal sealed class EffectRenderPasses : IDisposable
    {
        private readonly Material _screen;
        private readonly GeometryPass _main = new(EffectDrawView.PassMain, RenderPassEvent.AfterRenderingTransparents);
        private readonly GeometryPass _dtt = new(EffectDrawView.PassDtt, (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 2));
        private readonly GeometryPass _after = new(EffectDrawView.PassAfterPost, (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 1));
        private readonly ScreenPass _overlay;
        internal EffectRenderPasses()
        {
            var shader = Resources.Load<Shader>("ClassicScreenEffects");
            if (shader)
            {
                _screen = CoreUtils.CreateEngineMaterial(shader);
                _overlay = new ScreenPass(_screen);
            }
        }
        internal void Enqueue(ScriptableRenderer renderer)
        {
            var view = EffectsRuntime.Instance;
            if (view == null) return;
            if (view.Draw.HasPass(EffectDrawView.PassMain)) renderer.EnqueuePass(_main);
            if (view.Draw.HasPass(EffectDrawView.PassDtt)) renderer.EnqueuePass(_dtt);
            if (view.Draw.HasPass(EffectDrawView.PassAfterPost)) renderer.EnqueuePass(_after);
            if (_overlay != null && (view.Fade.Visible || view.Distortion.Visible || view.Filter.Visible)) renderer.EnqueuePass(_overlay);
        }
        public void Dispose() => CoreUtils.Destroy(_screen);

        private sealed class GeometryPass : ScriptableRenderPass
        {
            private static readonly int CopyId = Shader.PropertyToID("_ffx_effect_copy");
            private readonly int _kind;
            internal GeometryPass(int kind, RenderPassEvent ev) { _kind = kind; renderPassEvent = ev; requiresIntermediateTexture = true; }
            private sealed class Data { public EffectDrawView Draw; public int Pass; public TextureHandle Copy; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var draw = EffectsRuntime.Instance.Draw;
                var resources = data.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                TextureHandle copy = default;
                if (draw.NeedsCopy[_kind]) copy = Copy(graph, target, "FFX effect framebuffer copy");
                using var builder = graph.AddRasterRenderPass<Data>("FFX effect geometry", out var pass);
                pass.Draw = draw; pass.Pass = _kind; pass.Copy = copy;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                if (copy.IsValid()) { builder.UseTexture(copy); builder.AllowGlobalStateModification(true); }
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    if (p.Copy.IsValid())
                    {
                        ctx.cmd.SetGlobalTexture(CopyId, p.Copy);
                        FrameBufferSample.Bind(ctx.cmd, ctx.GetTextureUVOrigin(p.Copy));
                    }
                    p.Draw.DrawPass(ctx.cmd, p.Pass);
                });
            }
        }

        private static TextureHandle Copy(RenderGraph graph, TextureHandle target, string name)
        {
            var desc = graph.GetTextureDesc(target);
            desc.name = name; desc.clearBuffer = false;
            var copy = graph.CreateTexture(desc);
            graph.AddBlitPass(target, copy, Vector2.one, Vector2.zero, passName: name);
            return copy;
        }

        private sealed class ScreenPass : ScriptableRenderPass
        {
            private static readonly int ColorId = Shader.PropertyToID("_ffx_overlay_colour");
            private static readonly int CopyId = Shader.PropertyToID("_ffx_effect_copy");
            private readonly Material _mat;
            internal ScreenPass(Material mat) { _mat = mat; renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 2); requiresIntermediateTexture = true; }
            private sealed class Data
            {
                public Material Mat;
                public Color Colour;
                public int Blend;
                public Mesh Grid;
                public TextureHandle Copy;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var f = EffectsRuntime.Instance;
                var resources = data.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                if (f.Fade.Visible) target = Overlay(graph, target, "FFX screen fade", f.Fade.Colour, f.Fade.Blend);
                if (f.Distortion.Visible)
                {
                    var copy = Copy(graph, target, "FFX distortion input");
                    Record(graph, copy, target, "FFX distortion", default, 3, f.Distortion.Grid);
                }
                if (f.Filter.Visible)
                    foreach (var (colour, subtract) in f.Filter.Shown)
                        if (colour.a > 0) target = Overlay(graph, target, "FFX screen filter", colour, subtract ? 2 : 0);
                resources.cameraColor = target;
            }
            private TextureHandle Overlay(RenderGraph graph, TextureHandle source, string label, Color colour, int blend)
            {
                // Post-glow colour is linear. Sample it to reproduce classic gamma blending
                // without reading the attachment we are writing or moving the overlay before glow.
                var desc = graph.GetTextureDesc(source);
                desc.name = label; desc.clearBuffer = false;
                var target = graph.CreateTexture(desc);
                Record(graph, source, target, label, colour, blend, null);
                return target;
            }
            private void Record(RenderGraph graph, TextureHandle source, TextureHandle target, string label, Color colour, int blend, Mesh grid)
            {
                using var builder = graph.AddRasterRenderPass<Data>(label, out var pass);
                pass.Mat = _mat; pass.Colour = colour; pass.Blend = blend; pass.Grid = grid; pass.Copy = source;
                builder.SetRenderAttachment(target, 0, grid == null ? AccessFlags.WriteAll : AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.UseTexture(source);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(CopyId, p.Copy);
                    if (p.Grid != null) FrameBufferSample.Bind(ctx.cmd, ctx.GetTextureUVOrigin(p.Copy));
                    if (p.Grid != null) ctx.cmd.DrawMesh(p.Grid, Matrix4x4.identity, p.Mat, 0, p.Blend);
                    else Quad(ctx.cmd, p.Mat, p.Colour, p.Blend);
                });
            }
            private static void Quad(RasterCommandBuffer cmd, Material mat, Color color, int pass)
            {
                cmd.SetGlobalVector(ColorId, new Vector4(color.r, color.g, color.b, color.a));
                cmd.DrawProcedural(Matrix4x4.identity, mat, pass, MeshTopology.Triangles, 3, 1);
            }
        }
    }

    /// <summary>
    /// Where a framebuffer effect samples the screen copy. The game's UVs are y-down
    /// (v = 0 is the top of the screen): the DTT copy's first row is the screen's top,
    /// and D3D samples that row at v = 0. Unity's intermediate copy has shader UV (0, 0)
    /// at the visual bottom on every API, so that case flips V. A top-left copy (the
    /// backbuffer on Vulkan or D3D) does not. The distortion grid's captured UVs are
    /// already in the same y-down space.
    /// </summary>
    internal static class FrameBufferSample
    {
        private static readonly int OriginId = Shader.PropertyToID("_ffx_copy_bottom_left");
        private static bool _logged;

        internal static bool BottomLeft(TextureUVOrigin origin) => origin == TextureUVOrigin.BottomLeft;

        /// <summary>The sample UV for a y-down game UV on a copy of the given origin.</summary>
        internal static Vector2 Uv(Vector2 gameUv, bool copyOriginBottomLeft) =>
            copyOriginBottomLeft ? new Vector2(gameUv.x, 1f - gameUv.y) : gameUv;

        internal static void Bind(RasterCommandBuffer cmd, TextureUVOrigin origin)
        {
            bool bottom = BottomLeft(origin);
            cmd.SetGlobalFloat(OriginId, bottom ? 1f : 0f);
            if (_logged) return;
            _logged = true;
            Debug.Log("ffx framebuffer copy origin: " + (bottom ? "bottom-left (flip V)" : "top-left (no flip)"));
        }
    }
}
