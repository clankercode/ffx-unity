// FFXU (lane B143, faceted-models): custom-drawn geometry joins URP's depth-normals prepass.
#nullable enable
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AmbientOcclusion
{
    /// <summary>
    /// SSAO reads the meshes' own normals (<c>Source: DepthNormals</c>, lane B143): with <c>Source: Depth</c> it
    /// rebuilt each pixel's normal from the depth buffer, which gives every triangle of a low-polygon model one flat
    /// normal, and the occlusion then drew the facets (the owner's "high res models ... look polygonal sometimes").
    /// URP's depth-normals prepass draws renderers only, so geometry a feature draws itself (the GPU flora and grass,
    /// at AfterRenderingOpaques) would be missing from <c>_CameraNormalsTexture</c> and, because the prepass then
    /// writes the camera depth texture directly instead of copying it after the opaques, from
    /// <c>_CameraDepthTexture</c> too (the Remastered water reads it). A subclass draws that geometry again here, with
    /// its material's <c>DepthNormals</c> pass, right after URP's prepass.
    /// </summary>
    internal abstract class DepthNormalsPrepassPass : ScriptableRenderPass
    {
        protected DepthNormalsPrepassPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPrePasses;
        }

        /// <summary>The pass name in the frame debugger and profiler.</summary>
        protected abstract string PassName { get; }

        /// <summary>Draws the geometry with each material's <c>DepthNormals</c> pass.</summary>
        protected abstract void Draw(RasterCommandBuffer cmd);

        /// <summary>
        /// Whether URP runs its depth-normals prepass this frame: SSAO is on (Remastered only), and the shipped SSAO
        /// reads <c>Source: DepthNormals</c> (checked by <c>AmbientOcclusionTests</c>).
        /// </summary>
        internal static bool Wanted => AmbientOcclusionRuntime.Active;

        /// <summary>
        /// Lane B438: renderers a subclass draws by a renderer list (the two-pass character card cores), before
        /// <see cref="Draw"/>; the default is none.
        /// </summary>
        protected virtual RendererListHandle RendererList(RenderGraph graph, ContextContainer data) => default;

        private sealed class Data { public DepthNormalsPrepassPass Owner = null!; public RendererListHandle List; }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
        {
            if (!Wanted) return;
            var resources = data.Get<UniversalResourceData>();
            var normals = resources.cameraNormalsTexture;
            var depth = resources.cameraDepthTexture;
            if (!normals.IsValid() || !depth.IsValid()) return;
            // The prepass renders into the camera depth texture only when it is a depth format (forward, no depth
            // priming); otherwise URP copies depth later and the flora's own pass is already in that copy.
            var desc = graph.GetTextureDesc(depth);
            if (!GraphicsFormatUtility.IsDepthFormat(desc.format)) return;
            var list = RendererList(graph, data);
            using var builder = graph.AddRasterRenderPass<Data>(PassName, out var pass);
            pass.Owner = this;
            pass.List = list;
            if (list.IsValid()) builder.UseRendererList(list);
            builder.SetRenderAttachment(normals, 0, AccessFlags.ReadWrite);
            builder.SetRenderAttachmentDepth(depth, AccessFlags.ReadWrite);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
            {
                if (p.List.IsValid()) ctx.cmd.DrawRendererList(p.List);
                p.Owner.Draw(ctx.cmd);
            });
        }
    }
}
