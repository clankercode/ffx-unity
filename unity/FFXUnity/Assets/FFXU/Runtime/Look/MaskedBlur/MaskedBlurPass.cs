using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// A full-screen <see cref="MaskedBlur"/> over a camera's picture: set <see cref="Settings"/> and
    /// <see cref="Mask"/>, then enqueue it from a renderer feature. The camera's colour becomes the blurred picture.
    /// </summary>
    public sealed class MaskedBlurPass : ScriptableRenderPass
    {
        public MaskedBlurSettings Settings = MaskedBlurSettings.Default;
        /// <summary>
        /// The mask: a render texture or (through <c>RTHandles.Alloc(texture)</c>) any texture. Its own filter and
        /// wrap modes apply. Null blurs everything at the maximum radius.
        /// </summary>
        public RTHandle Mask;
        /// <summary>
        /// The picture to blur, in place of the camera's own (a captured still, another camera's texture). The
        /// camera's colour is then replaced by the blurred picture, so a camera that draws nothing can show it.
        /// </summary>
        public RTHandle Source;
        /// <summary>For cost measurements only: the blur is applied this many times in a row.</summary>
        internal int Repeat = 1;

        public MaskedBlurPass(RenderPassEvent when = RenderPassEvent.AfterRenderingPostProcessing)
        {
            renderPassEvent = when;
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            if (!MaskedBlur.Supported) return;
            var resources = frameData.Get<UniversalResourceData>();
            // A camera that draws straight to the back buffer has no picture to read: leave it alone.
            if (resources.isActiveTargetBackBuffer) return;
            var mask = Has(Mask) ? graph.ImportTexture(Mask) : TextureHandle.nullHandle;
            var colour = resources.activeColorTexture;
            if (Has(Source))
            {
                // another picture in the camera's place: the result keeps the camera target's size and format
                var info = graph.GetRenderTargetInfo(colour);
                var shown = graph.CreateTexture(new TextureDesc(info.width, info.height)
                {
                    colorFormat = info.format, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                    name = "Masked blur result",
                });
                MaskedBlur.Record(graph, graph.ImportTexture(Source), mask, Settings, shown);
                colour = shown;
            }
            else colour = MaskedBlur.Record(graph, colour, mask, Settings);
            for (int i = 1; i < Repeat; i++) colour = MaskedBlur.Record(graph, colour, mask, Settings);
            resources.cameraColor = colour;
        }

        private static bool Has(RTHandle handle) => handle != null && (handle.rt != null || handle.externalTexture != null);
    }
}
