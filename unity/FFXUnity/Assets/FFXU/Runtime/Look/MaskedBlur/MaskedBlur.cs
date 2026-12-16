using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Blur-from-mask: blurs a source texture by an amount that varies per pixel with a mask texture.
    /// <code>MaskedBlur.Record(graph, source, mask, settings, destination);</code>
    /// The source is halved into a pyramid once (dual Kawase, up to <see cref="MaxLevels"/> small textures); the
    /// last pass reads, for each pixel, the two levels around the radius its mask value asks for, each through a
    /// smooth (bicubic) filter, and mixes them. The radius therefore changes continuously across the picture:
    /// no banding between levels and no halo where the mask changes.
    /// <para>Records only raster passes with pooled pass data: nothing is allocated per frame.</para>
    /// </summary>
    public static class MaskedBlur
    {
        public const int MaxLevels = 7;
        /// <summary>
        /// The largest blur the pyramid reaches: a Gaussian sigma of 96 pixels of the source, whatever its size
        /// (so 96 at 1080 lines, and the same 96 source pixels, half as wide on screen, at 2160).
        /// </summary>
        public const float MaxRadius = 96f;
        /// <summary>The picture height the settings' pixel sizes are written for.</summary>
        public const float ReferenceHeight = 1080f;
        /// <summary>Sigma, in source pixels, of pyramid level 1 read through the smooth filter; level k is 2^(k-1) times it.</summary>
        public const float Level1Sigma = 1.5f;
        /// <summary>The mask's slope (for the refraction) is the difference over this many reference pixels either way.</summary>
        public const float GradientStep = 3f;

        private static readonly int SourceId = Shader.PropertyToID("_MbSource");
        private static readonly int SourceTexelId = Shader.PropertyToID("_MbSourceTexel");
        private static readonly int MaskId = Shader.PropertyToID("_MbMask");
        private static readonly int LevelSizeId = Shader.PropertyToID("_MbLevelSize");
        private static readonly int MaskStId = Shader.PropertyToID("_MbMaskST");
        private static readonly int MaskChannelId = Shader.PropertyToID("_MbMaskChannel");
        private static readonly int MaskToneId = Shader.PropertyToID("_MbMaskTone");
        private static readonly int MaskStepId = Shader.PropertyToID("_MbMaskStep");
        private static readonly int BlurId = Shader.PropertyToID("_MbBlur");
        private static readonly int OpticsId = Shader.PropertyToID("_MbOptics");
        private static readonly int TintId = Shader.PropertyToID("_MbTint");
        private static readonly int LightId = Shader.PropertyToID("_MbLight");
        private static readonly int DitherId = Shader.PropertyToID("_MbDither");
        private static readonly int[] LevelIds =
        {
            Shader.PropertyToID("_MbLevel1"), Shader.PropertyToID("_MbLevel2"), Shader.PropertyToID("_MbLevel3"),
            Shader.PropertyToID("_MbLevel4"), Shader.PropertyToID("_MbLevel5"), Shader.PropertyToID("_MbLevel6"),
            Shader.PropertyToID("_MbLevel7"),
        };
        private static readonly string[] LevelNames =
        {
            "Masked blur level 1", "Masked blur level 2", "Masked blur level 3", "Masked blur level 4",
            "Masked blur level 5", "Masked blur level 6", "Masked blur level 7",
        };

        private static Material _material;
        private static bool _looked;
        /// <summary>The blur's material; null when the shader is missing or the device can't run it.</summary>
        public static Material Material
        {
            get
            {
                if (_material == null && !_looked)
                {
                    _looked = true;
                    var shader = Resources.Load<Shader>("MaskedBlur");
                    if (shader != null && shader.isSupported) _material = CoreUtils.CreateEngineMaterial(shader);
                }
                return _material;
            }
        }
        /// <summary>Whether this device can run the blur (callers fall back to their plain look when not).</summary>
        public static bool Supported => Material != null;

        private static GraphicsFormat _askedFormat = GraphicsFormat.None, _workingFormat = GraphicsFormat.None;
        /// <summary>
        /// The format of the blur's own textures (the pyramid, a result it makes) for a source of this format: the
        /// source's, when the device can draw into it and filter it; otherwise a plain one of the same kind (a
        /// compressed or three-channel texture as the source, a captured still for instance).
        /// </summary>
        public static GraphicsFormat WorkingFormat(GraphicsFormat source)
        {
            if (source == _askedFormat) return _workingFormat;
            const GraphicsFormatUsage use = GraphicsFormatUsage.Render | GraphicsFormatUsage.Sample | GraphicsFormatUsage.Linear;
            _askedFormat = source;
            return _workingFormat = source != GraphicsFormat.None && SystemInfo.IsFormatSupported(source, use) ? source : FallbackFormat(source);
        }

        /// <summary>The plain format that stands in for one the device cannot draw into: sRGB, HDR or neither, as it is.</summary>
        internal static GraphicsFormat FallbackFormat(GraphicsFormat source) =>
            GraphicsFormatUtility.IsSRGBFormat(source) ? GraphicsFormat.R8G8B8A8_SRGB
            : GraphicsFormatUtility.IsHalfFormat(source) || GraphicsFormatUtility.IsFloatFormat(source) ? GraphicsFormat.R16G16B16A16_SFloat
            : GraphicsFormat.R8G8B8A8_UNorm;

        /// <summary>The values the composite pass needs, worked out from the settings and the textures' sizes.</summary>
        public struct Uniforms
        {
            public Vector4 MaskSt, MaskChannel, MaskTone, MaskStep, Blur, Optics, Tint, Light, Dither;
        }

        /// <summary>
        /// Pyramid levels needed for a largest sigma (source pixels) on a source of this size: up to the first
        /// level at least that blurred (a sigma that is exactly a level's own needs none beyond it), and none
        /// smaller than four pixels. Every level is a render pass, and a pass costs more on the frame than its GPU
        /// time, so none is made that the composite would not read.
        /// </summary>
        public static int LevelsFor(float maxSigma, int width, int height)
        {
            if (maxSigma <= 0) return 0;
            int wanted = maxSigma <= Level1Sigma ? 1 : 1 + Mathf.CeilToInt(Mathf.Log(maxSigma / Level1Sigma, 2f) - 1e-4f);
            int possible = 0;
            for (int w = width, h = height; possible < MaxLevels && w >= 8 && h >= 8; w /= 2, h /= 2) possible++;
            return Mathf.Clamp(wanted, 0, possible);
        }

        /// <summary>The composite pass's values and the pyramid's level count for these settings (also for tools and tests).</summary>
        public static void Compute(in MaskedBlurSettings s, int width, int height, bool hasMask, bool destinationIsSrgb,
            out Uniforms u, out int levels)
        {
            float pixels = height / ReferenceHeight;
            float min = Mathf.Clamp(s.MinRadius * pixels, 0, MaxRadius), max = Mathf.Clamp(s.MaxRadius * pixels, 0, MaxRadius);
            float most = Mathf.Max(min, max);
            levels = most > 0 ? LevelsFor(Mathf.Max(most, Mathf.Clamp(s.PyramidRadius * pixels, 0, MaxRadius)), width, height) : 0;
            u.MaskSt = new Vector4(s.MaskScale.x, s.MaskScale.y, s.MaskOffset.x, s.MaskOffset.y);
            u.MaskChannel = s.MaskChannel;
            u.MaskTone = new Vector4(s.MaskContrast, s.MaskBias, s.Polarity == MaskPolarity.BrightIsBlurred ? 1 : 0, hasMask ? 1 : 0);
            // The mask's slope is read over a fixed distance on the picture, so the bend does not change with the
            // mask's resolution.
            u.MaskStep = new Vector4(GradientStep / ReferenceHeight * height / Mathf.Max(1, width) * s.MaskScale.x,
                GradientStep / ReferenceHeight * s.MaskScale.y, 0, 0);
            u.Blur = new Vector4(min, max, levels, s.ShowAmount ? 1 : 0);
            float bendX = pixels / Mathf.Max(1, width), bendY = pixels / Mathf.Max(1, height);
            u.Optics = hasMask
                ? new Vector4(s.Refraction * bendX, s.Refraction * bendY, s.Chromatic * bendX, s.Chromatic * bendY)
                : Vector4.zero;
            u.Tint = new Vector4(s.Tint.r * s.Brightness, s.Tint.g * s.Brightness, s.Tint.b * s.Brightness, s.Saturation);
            u.Light = new Vector4(s.Light.r, s.Light.g, s.Light.b, 0);
            // (z: 1 when the result is opaque, lane B429)
            u.Dither = new Vector4(Mathf.Max(min, max) > 0 ? .5f / 255f : 0, destinationIsSrgb ? 1 : 0, s.Opaque ? 1 : 0, 0);
        }

        // Recording runs on one thread: the levels of the pyramid being recorded.
        private static readonly TextureHandle[] ScratchLevels = new TextureHandle[MaxLevels];
        private static readonly Vector4[] ScratchSize = new Vector4[MaxLevels + 1];

        private sealed class DownData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source;
            public Vector4 SourceTexel;
        }

        private sealed class CompositeData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source, Mask;
            public readonly TextureHandle[] Levels = new TextureHandle[MaxLevels];
            public readonly Vector4[] LevelSize = new Vector4[MaxLevels + 1];
            public int LevelCount;
            public Uniforms Uniforms;
        }

        /// <summary>
        /// Records the blur of <paramref name="source"/> into <paramref name="destination"/> (a different texture;
        /// any size). <paramref name="mask"/> may be <see cref="TextureHandle.nullHandle"/>: the whole picture then
        /// takes the maximum radius. The destination keeps the source's alpha. Does nothing when
        /// <see cref="Supported"/> is false.
        /// </summary>
        public static void Record(RenderGraph graph, TextureHandle source, TextureHandle mask, in MaskedBlurSettings settings,
            TextureHandle destination) => Record(graph, source, mask, settings, destination, Material);

        /// <summary>
        /// As the five-argument <c>Record</c>, with the caller's own instance of the blur's material (the tests', where the device reports the shader
        /// unsupported and <see cref="Material"/> is null).
        /// </summary>
        public static void Record(RenderGraph graph, TextureHandle source, TextureHandle mask, in MaskedBlurSettings settings,
            TextureHandle destination, Material material)
        {
            if (material == null || !source.IsValid() || !destination.IsValid()) return;
            // (the target info, not the texture description: it is also known for an imported plain texture)
            var sourceInfo = graph.GetRenderTargetInfo(source);
            int width = sourceInfo.width, height = sourceInfo.height;
            if (width <= 0 || height <= 0) return;
            bool hasMask = mask.IsValid();
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(graph.GetRenderTargetInfo(destination).format);
            Compute(settings, width, height, hasMask, srgb, out var uniforms, out int levels);

            // The pyramid first (the graph runs passes in the order they are added): each level is the one above
            // it, halved. The levels are small (a third of the source's pixels in all), keep the source's format
            // (an sRGB source is blurred in linear light), and live only for this frame.
            var level = source;
            var format = WorkingFormat(sourceInfo.format);
            int w = width, h = height;
            ScratchSize[0] = new Vector4(width, height, 1f / width, 1f / height);
            for (int i = 0; i < levels; i++)
            {
                var from = level;
                var texel = new Vector4(1f / w, 1f / h, 0, 0);
                w = Mathf.Max(1, w / 2); h = Mathf.Max(1, h / 2);
                level = graph.CreateTexture(new TextureDesc(w, h)
                {
                    colorFormat = format, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                    name = LevelNames[i],
                });
                using (var down = graph.AddRasterRenderPass<DownData>(LevelNames[i], out var d))
                {
                    d.Material = material;
                    d.Block ??= new MaterialPropertyBlock();
                    d.Source = from; d.SourceTexel = texel;
                    down.UseTexture(from);
                    down.SetRenderAttachment(level, 0, AccessFlags.WriteAll);
                    down.SetRenderFunc(static (DownData p, RasterGraphContext ctx) =>
                    {
                        p.Block.SetTexture(SourceId, p.Source);
                        p.Block.SetVector(SourceTexelId, p.SourceTexel);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 0, MeshTopology.Triangles, 3, 1, p.Block);
                    });
                }
                ScratchLevels[i] = level;
                ScratchSize[i + 1] = new Vector4(w, h, 1f / w, 1f / h);
            }

            using var builder = graph.AddRasterRenderPass<CompositeData>("Masked blur composite", out var data);
            data.Material = material;
            data.Block ??= new MaterialPropertyBlock();
            data.Source = source; data.Mask = mask; data.LevelCount = levels; data.Uniforms = uniforms;
            for (int i = 0; i < MaxLevels; i++)
            {
                data.Levels[i] = i < levels ? ScratchLevels[i] : TextureHandle.nullHandle;
                if (i < levels) builder.UseTexture(ScratchLevels[i]);
            }
            for (int i = 0; i <= MaxLevels; i++) data.LevelSize[i] = ScratchSize[Mathf.Min(i, levels)];
            builder.UseTexture(source);
            if (hasMask) builder.UseTexture(mask);
            builder.SetRenderAttachment(destination, 0, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (CompositeData p, RasterGraphContext ctx) =>
            {
                var b = p.Block;
                b.SetTexture(SourceId, p.Source);
                // A level the radius never reaches still needs a texture bound: the source stands in.
                for (int i = 0; i < MaxLevels; i++) b.SetTexture(LevelIds[i], i < p.LevelCount ? p.Levels[i] : p.Source);
                b.SetTexture(MaskId, p.Mask.IsValid() ? p.Mask : p.Source);
                b.SetVectorArray(LevelSizeId, p.LevelSize);
                b.SetVector(MaskStId, p.Uniforms.MaskSt);
                b.SetVector(MaskChannelId, p.Uniforms.MaskChannel);
                b.SetVector(MaskToneId, p.Uniforms.MaskTone);
                b.SetVector(MaskStepId, p.Uniforms.MaskStep);
                b.SetVector(BlurId, p.Uniforms.Blur);
                b.SetVector(OpticsId, p.Uniforms.Optics);
                b.SetVector(TintId, p.Uniforms.Tint);
                b.SetVector(LightId, p.Uniforms.Light);
                b.SetVector(DitherId, p.Uniforms.Dither);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 1, MeshTopology.Triangles, 3, 1, p.Block);
            });
        }

        /// <summary>
        /// Records the blur into a new texture shaped like the source and returns it (the source itself when the
        /// blur can't run), for callers that replace their colour target with the result.
        /// </summary>
        public static TextureHandle Record(RenderGraph graph, TextureHandle source, TextureHandle mask, in MaskedBlurSettings settings)
        {
            if (Material == null || !source.IsValid()) return source;
            var info = graph.GetRenderTargetInfo(source);
            if (info.width <= 0 || info.height <= 0) return source;
            var destination = graph.CreateTexture(new TextureDesc(info.width, info.height)
            {
                colorFormat = WorkingFormat(info.format), filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                name = "Masked blur result",
            });
            Record(graph, source, mask, settings, destination);
            return destination;
        }
    }
}
