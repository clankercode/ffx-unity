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
        private readonly GeometryPass _dtt = new(EffectDrawView.PassDtt, (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1));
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
                if (draw.NeedsCopy) copy = Copy(graph, target, "FFX effect framebuffer copy");
                using var builder = graph.AddRasterRenderPass<Data>("FFX effect geometry", out var pass);
                pass.Draw = draw; pass.Pass = _kind; pass.Copy = copy;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                if (copy.IsValid()) { builder.UseTexture(copy); builder.AllowGlobalStateModification(true); }
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    if (p.Copy.IsValid()) ctx.cmd.SetGlobalTexture(CopyId, p.Copy);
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
                public ScreenFadeView Fade;
                public ScreenFilterView Filters;
                public Mesh Grid;
                public TextureHandle Copy;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var f = EffectsRuntime.Instance;
                var target = data.Get<UniversalResourceData>().activeColorTexture;
                if (f.Fade.Visible) Record(graph, target, "FFX screen fade", f.Fade, null, null, default);
                if (f.Distortion.Visible)
                {
                    var copy = Copy(graph, target, "FFX distortion input");
                    Record(graph, target, "FFX distortion", null, null, f.Distortion.Grid, copy);
                }
                if (f.Filter.Visible) Record(graph, target, "FFX screen filters", null, f.Filter, null, default);
            }
            private void Record(RenderGraph graph, TextureHandle target, string label, ScreenFadeView fade, ScreenFilterView filters, Mesh grid, TextureHandle copy)
            {
                using var builder = graph.AddRasterRenderPass<Data>(label, out var pass);
                pass.Mat = _mat; pass.Fade = fade; pass.Filters = filters; pass.Grid = grid; pass.Copy = copy;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                if (copy.IsValid()) builder.UseTexture(copy);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    if (p.Fade != null) Quad(ctx.cmd, p.Mat, p.Fade.Colour, p.Fade.Blend);
                    if (p.Copy.IsValid())
                    {
                        ctx.cmd.SetGlobalTexture(CopyId, p.Copy);
                        ctx.cmd.DrawMesh(p.Grid, Matrix4x4.identity, p.Mat, 0, 3);
                    }
                    if (p.Filters != null)
                        foreach (var (colour, subtract) in p.Filters.Shown)
                            if (colour.a > 0) Quad(ctx.cmd, p.Mat, colour, subtract ? 2 : 0);
                });
            }
            private static void Quad(RasterCommandBuffer cmd, Material mat, Color color, int pass)
            {
                cmd.SetGlobalVector(ColorId, new Vector4(color.r, color.g, color.b, color.a));
                cmd.DrawProcedural(Matrix4x4.identity, mat, pass, MeshTopology.Triangles, 3, 1);
            }
        }
    }
}
