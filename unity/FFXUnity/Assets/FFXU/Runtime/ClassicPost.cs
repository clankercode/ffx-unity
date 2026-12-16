// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicPost.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: URP RenderGraph UNorm target and post blits.
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime
{
    public sealed class ClassicPost : ScriptableRendererFeature
    {
        private Material _material, _menuBlur;
        private UI.PcMenuBackdrop.CapturePass _menuCapture;
        private BeginPass _begin;
        private CardCorePass _cardCore;
        private CardCorePrepass _cardCorePrepass;
        private UiOverlayPass _uiOverlay;
        private DecodePass _decode;
        private GlowPass _glowBefore, _glowAfter;
        private Effects.EffectRenderPasses _effects;
        public override void Create()
        {
            CoreUtils.Destroy(_material);
            CoreUtils.Destroy(_menuBlur);
            var blurShader = Resources.Load<Shader>("PcMenuBlur");
            _menuBlur = blurShader != null ? CoreUtils.CreateEngineMaterial(blurShader) : null;
            _menuCapture = _menuBlur != null ? new UI.PcMenuBackdrop.CapturePass(_menuBlur) : null;
            _effects?.Dispose();
            _effects = new Effects.EffectRenderPasses();
            var shader = Resources.Load<Shader>("ClassicPost");
            _material = shader != null ? CoreUtils.CreateEngineMaterial(shader) : null;
            _begin = new BeginPass();
            _cardCore = new CardCorePass();
            _cardCorePrepass = new CardCorePrepass();
            _uiOverlay = new UiOverlayPass();
            _decode = new DecodePass(_material);
            _glowBefore = new GlowPass(_material, RenderPassEvent.AfterRenderingTransparents);
            _glowAfter = new GlowPass(_material, (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1));
        }
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            if (_cardCore != null && data.cameraData.cameraType != CameraType.Preview)
            {
                renderer.EnqueuePass(_cardCore);
                // lane B438: the cores' depth and normals for SSAO (only while URP's depth-normals prepass runs)
                if (_cardCorePrepass != null && Looks.AmbientOcclusion.DepthNormalsPrepassPass.Wanted)
                    renderer.EnqueuePass(_cardCorePrepass);
            }
            if (_material == null || data.cameraData.camera != StateView3D.ClassicCamera) return;
            renderer.EnqueuePass(_begin);
            // Main shares the before-Glow event and is enqueued later. DTT always follows glow.
            if (Shader.GetGlobalVector("_ffx_glow").z > 0)
                renderer.EnqueuePass(Effects.EffectsRuntime.Instance?.Draw.Capture.GlowAfterMain == true
                    ? _glowAfter : _glowBefore);
            renderer.EnqueuePass(_decode);
            _effects.Enqueue(renderer);
            if (_uiOverlay != null && MapLayers.UiOverlayActive) renderer.EnqueuePass(_uiOverlay);
            if (_menuCapture != null && UI.PcMenuBackdrop.Current?.WantsCapture == true) renderer.EnqueuePass(_menuCapture);
            UI.Ui.Instance?.SaveCapture.Enqueue(renderer);
            Looks.LookPasses.Enqueue(renderer);
        }
        protected override void Dispose(bool disposing) { CoreUtils.Destroy(_material); CoreUtils.Destroy(_menuBlur); _effects?.Dispose(); }

        /// <summary>
        /// Lane B336: the opaque character card core pass, after the opaque body and before GroundShadowView,
        /// HorizonFillPass, RoomSideFill, and RenderTransparents. Lane B438: before URP's AfterOpaque SSAO too (it runs at
        /// <c>BeforeRenderingTransparents</c>), so the core is shaded like the skin beside it, by its own depth and normal
        /// (<see cref="CardCorePrepass"/>); B336 drew it after the SSAO, which left Kimahri's beard a lighter U on his
        /// darkened chin in Remastered.
        /// </summary>
        internal const RenderPassEvent CardCoreEvent = RenderPassEvent.AfterRenderingOpaques;

        /// <summary>
        /// Lane B438: the card cores join URP's depth-normals prepass (their <c>FFXU_CardCoreDepthNormals</c> pass), so
        /// SSAO reads the core's own depth and normal and never darkens it by the wall or body behind it (B336's creases).
        /// </summary>
        private sealed class CardCorePrepass : Looks.AmbientOcclusion.DepthNormalsPrepassPass
        {
            private static readonly ShaderTagId Tag = new ShaderTagId(ClassicMaterials.CardCoreDepthNormalsPassName);
            protected override string PassName => "FFXU character card core depth normals";
            protected override RendererListHandle RendererList(RenderGraph graph, ContextContainer frameData)
            {
                var rendering = frameData.Get<UniversalRenderingData>();
                var camera = frameData.Get<UniversalCameraData>();
                var light = frameData.Get<UniversalLightData>();
                var draw = RenderingUtils.CreateDrawingSettings(Tag, rendering, camera, light, SortingCriteria.CommonOpaque);
                var filter = new FilteringSettings(RenderQueueRange.transparent, camera.camera.cullingMask);
                return graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, filter));
            }
            protected override void Draw(RasterCommandBuffer cmd) { }
        }

        private sealed class CardCorePass : ScriptableRenderPass
        {
            private static readonly ShaderTagId Tag = new ShaderTagId(ClassicMaterials.CardCorePassName);
            private sealed class Data { public RendererListHandle List; }
            public CardCorePass() { renderPassEvent = CardCoreEvent; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (!resources.activeColorTexture.IsValid() || !resources.activeDepthTexture.IsValid()) return;
                var rendering = frameData.Get<UniversalRenderingData>();
                var camera = frameData.Get<UniversalCameraData>();
                var light = frameData.Get<UniversalLightData>();
                var draw = RenderingUtils.CreateDrawingSettings(Tag, rendering, camera, light, SortingCriteria.CommonOpaque);
                var filter = new FilteringSettings(RenderQueueRange.transparent, camera.camera.cullingMask);
                var list = graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, filter));
                using var builder = graph.AddRasterRenderPass<Data>("FFXU character card core", out var pass);
                pass.List = list;
                builder.UseRendererList(list);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                if (resources.mainShadowsTexture.IsValid()) builder.UseTexture(resources.mainShadowsTexture);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(p.List));
            }
        }
        /// <summary>
        /// Lane B380: draws UI prerender overlay 2D layers (Airship NavMap <c>hiku21</c>, route maps <c>swin02</c>/<c>slik00</c>)
        /// after 3D main/DTT VFX (<c>EffectRenderPasses</c> at <c>AfterRenderingTransparents</c>..+2) and before
        /// <c>DecodePass</c> / <c>ScreenPass</c>, matching <c>FFX.exe</c>'s <c>PhyreScene_DrawUIPrerenderScene</c>.
        /// Enqueued only while <see cref="MapLayers.UiOverlayActive"/> is true (zero cost elsewhere).
        /// </summary>
        internal const RenderPassEvent UiOverlayEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 3);

        private sealed class UiOverlayPass : ScriptableRenderPass
        {
            private static readonly ShaderTagId Tag = new ShaderTagId(ClassicMaterials.UiOverlayPassName);
            private sealed class Data { public RendererListHandle List; }
            public UiOverlayPass() { renderPassEvent = UiOverlayEvent; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (!resources.activeColorTexture.IsValid()) return;
                var rendering = frameData.Get<UniversalRenderingData>();
                var camera = frameData.Get<UniversalCameraData>();
                var light = frameData.Get<UniversalLightData>();
                var draw = RenderingUtils.CreateDrawingSettings(Tag, rendering, camera, light, SortingCriteria.RenderQueue);
                var filter = new FilteringSettings(RenderQueueRange.transparent, camera.camera.cullingMask);
                var list = graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, filter));
                using var builder = graph.AddRasterRenderPass<Data>("FFXU UI prerender overlay", out var pass);
                pass.List = list;
                builder.UseRendererList(list);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid())
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(p.List));
            }
        }

        private sealed class BeginPass : ScriptableRenderPass
        {
            public BeginPass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPrePasses;
                requiresIntermediateTexture = true;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                var camera = data.Get<UniversalCameraData>();
                var desc = graph.GetTextureDesc(resources.cameraColor);
                desc.name = "Classic gamma (UNorm)";
                desc.colorFormat = GraphicsFormat.R8G8B8A8_UNorm;
                desc.clearBuffer = true;
                desc.clearColor = camera.backgroundColor;
                resources.cameraColor = graph.CreateTexture(desc);
            }
        }
        private sealed class GlowPass : ScriptableRenderPass
        {
            private readonly Material _material;
            public GlowPass(Material material, RenderPassEvent phase)
            {
                _material = material;
                renderPassEvent = phase;
                requiresIntermediateTexture = true;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                var source = resources.cameraColor;
                var desc = graph.GetTextureDesc(source);
                desc.clearBuffer = false;
                desc.name = "Classic gamma with glow";
                var destination = graph.CreateTexture(desc);
                // lane B65: the half-size blur targets are only ever blitted to and sampled: under MSAA the camera
                // colour's sample count would make them multisampled for nothing (memory and bandwidth)
                desc.msaaSamples = MSAASamples.None;
                desc.bindTextureMS = false;
                desc.width = Mathf.Max(1, desc.width / 2);
                desc.height = Mathf.Max(1, desc.height / 2);
                desc.name = "Classic glow result";
                var extract = graph.CreateTexture(desc);
                desc.name = "Classic glow horizontal";
                var horizontal = graph.CreateTexture(desc);
                desc.name = "Classic glow vertical";
                var vertical = graph.CreateTexture(desc);
                desc.name = "Classic glow up";
                var filtered = graph.CreateTexture(desc);
                // gd-ffx's passes: the glow map, the down pass's horizontal and vertical blurs
                // (each x spread + 1), the up pass's horizontal blur (x 1); the up pass's
                // vertical blur is read by the gamma combine
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, extract, _material, 0), passName: "Classic glow extract");
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(extract, horizontal, _material, 1), passName: "Classic glow horizontal");
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(horizontal, vertical, _material, 2), passName: "Classic glow vertical");
                using (var builder = graph.AddRasterRenderPass<Combine>("Classic glow up", out var pass))
                {
                    pass.Source = vertical; pass.Material = _material; pass.Index = 5;
                    builder.UseTexture(vertical);
                    builder.SetRenderAttachment(filtered, 0, AccessFlags.WriteAll);
                    builder.SetGlobalTextureAfterPass(filtered, Shader.PropertyToID("_ffx_glow_texture"));
                    builder.SetRenderFunc(static (Combine p, RasterGraphContext ctx) =>
                        Blitter.BlitTexture(ctx.cmd, p.Source, new Vector4(1,1,0,0),p.Material,p.Index));
                }
                using (var builder = graph.AddRasterRenderPass<Combine>("Classic glow combine", out var pass))
                {
                    pass.Source = source; pass.Material = _material; pass.Index = 3;
                    builder.UseTexture(source);
                    builder.UseTexture(filtered);
                    builder.SetRenderAttachment(destination, 0, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (Combine p, RasterGraphContext ctx) =>
                        Blitter.BlitTexture(ctx.cmd, p.Source, new Vector4(1,1,0,0),p.Material,p.Index));
                }
                resources.cameraColor = destination;
            }
        }
        private sealed class DecodePass : ScriptableRenderPass
        {
            private readonly Material _material;
            public DecodePass(Material material)
            {
                _material = material;
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                var source = resources.cameraColor;
                var desc = graph.GetTextureDesc(source);
                desc.clearBuffer = false;
                desc.name = "Classic decoded";
                // An sRGB attachment preserves an 8-bit step per gamma level.
                desc.colorFormat = GraphicsFormat.R8G8B8A8_SRGB;
                var destination = graph.CreateTexture(desc);
                _material.SetFloat("_PcBrightness", UI.OptionsPanel.Brightness);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, _material, 4), passName: "Classic decode");
                resources.cameraColor = destination;
            }
        }
        private sealed class Combine
        {
            public TextureHandle Source;
            public Material Material;
            public int Index;
        }
    }
}
