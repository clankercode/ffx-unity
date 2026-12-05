// FFXU (lane B63, anti-aliasing): full-screen FXAA and SMAA RenderGraph pass on LookPasses.
#nullable enable
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AntiAliasing
{
    /// <summary>
    /// Full-screen URP RenderGraph anti-aliasing pass (FXAA 3.11 or SMAA 1× High) for the classic 3D camera in
    /// Remastered. Runs at <c>AfterRenderingPostProcessing - 1</c> (after <c>ClassicPost.DecodePass</c>, screen
    /// filters, dream filter, and battle shatter; before menu backdrop capture, caustic glass, <c>GameUpscalePass</c>,
    /// UI Toolkit overlays, and movies), without enabling URP's post-processing path or default volume.
    /// Removed from <see cref="LookPasses"/> when AA is Off, MSAA, or in Classic look (zero overhead, zero pixels changed).
    /// </summary>
    public sealed class AntiAliasingPass : ScriptableRenderPass
    {
        private static AntiAliasingPass? _instance;
        private static bool _registered;

        /// <summary>Total frames where this pass actually ran FXAA or SMAA (for self-tests).</summary>
        public static int FramesApplied { get; private set; }
        /// <summary>Last post-AA mode executed by this pass.</summary>
        public static AntiAliasingMode LastAppliedMode { get; private set; } = AntiAliasingMode.Off;
        /// <summary>Last render-target pixel dimensions processed by this pass.</summary>
        public static Vector2Int LastSize { get; private set; }

        internal static void ResetCounters()
        {
            FramesApplied = 0;
            LastAppliedMode = AntiAliasingMode.Off;
            LastSize = Vector2Int.zero;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            Sync(AntiAliasingRuntime.ActiveMode);
        }

        /// <summary>Adds or removes the pass from <see cref="LookPasses"/> based on <paramref name="mode"/>.</summary>
        public static void Sync(AntiAliasingMode mode)
        {
            bool want = !GameSettings.ForceClassic && AntiAliasingSettings.UsesPostPass(mode);
            if (want)
            {
                _instance ??= new AntiAliasingPass();
                if (!_registered)
                {
                    LookPasses.Add(_instance);
                    _registered = true;
                }
            }
            else if (_registered && _instance != null)
            {
                LookPasses.Remove(_instance);
                _registered = false;
                LastAppliedMode = AntiAliasingMode.Off;
            }
        }

        public AntiAliasingPass()
        {
            // After ClassicPost.DecodePass (550), PassAfterPost (551), ScreenPass (552), DreamPass (553), ShatterPass (554);
            // before PcMenuBackdrop.CapturePass (600), MaskedBlurPass (600), GameUpscalePass (601), UI Toolkit, and movies.
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPostProcessing - 1);
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var mode = AntiAliasingRuntime.ActiveMode;
            if (!AntiAliasingSettings.UsesPostPass(mode) || !AntiAliasingResources.IsSupported(mode)) return;

            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            var cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.camera != StateView3D.ClassicCamera) return;

            var source = resources.cameraColor;
            if (!source.IsValid()) return;

            var srcInfo = graph.GetRenderTargetInfo(source);
            int w = srcInfo.width;
            int h = srcInfo.height;
            if (w <= 0 || h <= 0) return;

            GraphicsFormat fmt = srcInfo.format;
            var dst = graph.CreateTexture(new TextureDesc(w, h)
            {
                colorFormat = fmt,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = false,
                name = "FFXU AntiAliasing",
            });

            if (mode == AntiAliasingMode.Fxaa)
            {
                RecordFxaa(graph, source, dst, w, h, AntiAliasingResources.IsLinearSampled(fmt));
            }
            else if (mode == AntiAliasingMode.Smaa)
            {
                RecordSmaa(graph, source, dst, w, h);
            }
            else
            {
                return;
            }

            resources.cameraColor = dst;
            LastAppliedMode = mode;
            LastSize = new Vector2Int(w, h);
            FramesApplied++;
        }

        private static void RecordFxaa(RenderGraph graph, TextureHandle source, TextureHandle dst,
            int w, int h, bool inputLinear)
        {
            var mat = AntiAliasingResources.Fxaa;
            if (mat == null) return;

            using var builder = graph.AddRasterRenderPass<FxaaData>("FFXU AA FXAA", out var d);
            d.Material = mat;
            d.Block ??= new MaterialPropertyBlock();
            d.Source = source;
            d.SourceSize = new Vector4(w, h, 1f / w, 1f / h);
            d.InputLinear = inputLinear ? 1f : 0f;
            builder.UseTexture(source, AccessFlags.Read);
            builder.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (FxaaData p, RasterGraphContext ctx) =>
            {
                p.Block.Clear();
                p.Block.SetTexture(AntiAliasingResources.IdSource, p.Source);
                p.Block.SetVector(AntiAliasingResources.IdSourceSize, p.SourceSize);
                p.Block.SetFloat(AntiAliasingResources.IdInputLinear, p.InputLinear);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 0, MeshTopology.Triangles, 3, 1, p.Block);
            });
        }

        private static void RecordSmaa(RenderGraph graph, TextureHandle source, TextureHandle dst, int w, int h)
        {
            var mat = AntiAliasingResources.Smaa;
            var areaTex = AntiAliasingResources.SmaaAreaTex;
            var searchTex = AntiAliasingResources.SmaaSearchTex;
            if (mat == null || areaTex == null || searchTex == null) return;

            var metrics = new Vector4(1f / w, 1f / h, w, h);

            var edges = graph.CreateTexture(new TextureDesc(w, h)
            {
                colorFormat = AntiAliasingResources.SmaaEdgeFormat,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = true,
                clearColor = Color.clear,
                name = "FFXU SMAA Edges",
            });

            var stencil = graph.CreateTexture(new TextureDesc(w, h)
            {
                format = GraphicsFormatUtility.GetDepthStencilFormat(24),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = true,
                clearColor = Color.clear,
                name = "FFXU SMAA Stencil",
            });

            var blend = graph.CreateTexture(new TextureDesc(w, h)
            {
                colorFormat = GraphicsFormat.R8G8B8A8_UNorm,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = true,
                clearColor = Color.clear,
                name = "FFXU SMAA Weights",
            });

            // Pass 0: Color edge detection (writes stencil 64 where an edge is found).
            using (var edgePass = graph.AddRasterRenderPass<SmaaEdgeData>("FFXU AA SMAA Edge", out var d))
            {
                d.Material = mat;
                d.Block ??= new MaterialPropertyBlock();
                d.Source = source;
                d.Metrics = metrics;
                edgePass.UseTexture(source, AccessFlags.Read);
                edgePass.SetRenderAttachment(edges, 0, AccessFlags.Write);
                edgePass.SetRenderAttachmentDepth(stencil, AccessFlags.Write);
                edgePass.SetRenderFunc(static (SmaaEdgeData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(AntiAliasingResources.IdSource, p.Source);
                    p.Block.SetVector(AntiAliasingResources.IdMetrics, p.Metrics);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 0, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }

            // Pass 1: Blending weight calculation (stencil == 64 skips non-edge pixels).
            using (var weightPass = graph.AddRasterRenderPass<SmaaWeightData>("FFXU AA SMAA Weights", out var d))
            {
                d.Material = mat;
                d.Block ??= new MaterialPropertyBlock();
                d.Edges = edges;
                d.AreaTex = areaTex;
                d.SearchTex = searchTex;
                d.Metrics = metrics;
                weightPass.UseTexture(edges, AccessFlags.Read);
                weightPass.SetRenderAttachment(blend, 0, AccessFlags.Write);
                weightPass.SetRenderAttachmentDepth(stencil, AccessFlags.Read);
                weightPass.SetRenderFunc(static (SmaaWeightData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(AntiAliasingResources.IdSource, p.Edges);
                    p.Block.SetTexture(AntiAliasingResources.IdAreaTex, p.AreaTex);
                    p.Block.SetTexture(AntiAliasingResources.IdSearchTex, p.SearchTex);
                    p.Block.SetVector(AntiAliasingResources.IdMetrics, p.Metrics);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 1, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }

            // Pass 2: Neighborhood blending (blends original colour using computed weights).
            using (var blendPass = graph.AddRasterRenderPass<SmaaBlendData>("FFXU AA SMAA Blend", out var d))
            {
                d.Material = mat;
                d.Block ??= new MaterialPropertyBlock();
                d.Source = source;
                d.BlendTex = blend;
                d.Metrics = metrics;
                blendPass.UseTexture(source, AccessFlags.Read);
                blendPass.UseTexture(blend, AccessFlags.Read);
                blendPass.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
                blendPass.SetRenderFunc(static (SmaaBlendData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(AntiAliasingResources.IdSource, p.Source);
                    p.Block.SetTexture(AntiAliasingResources.IdBlendTex, p.BlendTex);
                    p.Block.SetVector(AntiAliasingResources.IdMetrics, p.Metrics);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 2, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }
        }

        private sealed class FxaaData
        {
            public Material Material = null!;
            public MaterialPropertyBlock Block = null!;
            public TextureHandle Source;
            public Vector4 SourceSize;
            public float InputLinear;
        }

        private sealed class SmaaEdgeData
        {
            public Material Material = null!;
            public MaterialPropertyBlock Block = null!;
            public TextureHandle Source;
            public Vector4 Metrics;
        }

        private sealed class SmaaWeightData
        {
            public Material Material = null!;
            public MaterialPropertyBlock Block = null!;
            public TextureHandle Edges;
            public Texture2D AreaTex = null!;
            public Texture2D SearchTex = null!;
            public Vector4 Metrics;
        }

        private sealed class SmaaBlendData
        {
            public Material Material = null!;
            public MaterialPropertyBlock Block = null!;
            public TextureHandle Source;
            public TextureHandle BlendTex;
            public Vector4 Metrics;
        }
    }
}
