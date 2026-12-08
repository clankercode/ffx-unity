// FFXU (lane B155, f11-movie-fill): smooth, high-quality ambient blur for movie pillar/letterboxes.
// Progressive 1/2 -> 1/4 -> 1/8 Dual-Kawase downsample, 13-tap separable Gaussian blur, and 4-tap cubic
// B-spline upsample with ambient tint and fixed spatial dither. Runs once per shown movie frame in one
// CommandBuffer; Classic and Remastered both use it (--movie-fill=off gives plain black bars).
#nullable enable
using System;
using FFXU.Runtime.Looks.Upscale;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Media
{
    internal enum MovieFillMode
    {
        Off = 0,
        Blur = 1,
        Legacy = 2,
    }

    internal sealed class MovieSideFill : IDisposable
    {
        internal const int LegacyWidth = 48, LegacyHeight = 27;
        /// <summary>Upper bound on the first downsample level so 4K movies stay within the same GPU budget.</summary>
        internal const int MaxDown1Width = 960, MaxDown1Height = 540;
        /// <summary>Reference blur-level height (720p / 8 = 90) used to keep blur radius constant across movie heights.</summary>
        private const float ReferenceBlurHeight = 90f;
        /// <summary>Fixed spatial dither half-amplitude in 8-bit display LSBs (hides banding on dark gradients).</summary>
        private const float DitherAmplitudeLsb = 0.5f;

        private static readonly int IdSource = Shader.PropertyToID("_FillSource");
        private static readonly int IdSourceSize = Shader.PropertyToID("_FillSourceSize");
        private static readonly int IdBlurStep = Shader.PropertyToID("_FillBlurStep");
        private static readonly int IdTint = Shader.PropertyToID("_FillTint");
        private static readonly int IdDecodeSrgb = Shader.PropertyToID("_FillDecodeSrgb");
        private static readonly int IdEncodeSrgb = Shader.PropertyToID("_FillEncodeSrgb");

        private static bool _shaderLoaded;
        private static Material? _material;

        private readonly CommandBuffer _cmd = new CommandBuffer { name = "FFXU Movie Side Fill" };
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

        private RenderTexture? _down1;
        private RenderTexture? _down2;
        private RenderTexture? _blurA;
        private RenderTexture? _blurB;
        private RenderTexture? _output;
        private RenderTexture? _legacy;

        private Texture? _lastSource;
        private long _lastFrame = long.MinValue;
        private int _lastWindowW, _lastWindowH, _lastSrcW, _lastSrcH;
        private MovieFillMode _lastMode = MovieFillMode.Off;

        internal int UpdatedFrames { get; private set; }
        internal bool HasAllocatedResources =>
            _down1 != null || _down2 != null || _blurA != null || _blurB != null || _output != null || _legacy != null;

        internal readonly struct FillPlan
        {
            internal readonly bool Needed;
            internal readonly Vector2Int PictureSize;
            internal readonly int SideBarWidth;
            internal readonly int TopBarHeight;
            internal readonly Vector2Int Down1;
            internal readonly Vector2Int Down2;
            internal readonly Vector2Int Blur;
            internal readonly Vector2Int Output;

            internal FillPlan(bool needed, Vector2Int pictureSize, int sideBarWidth, int topBarHeight,
                Vector2Int down1, Vector2Int down2, Vector2Int blur, Vector2Int output)
            {
                Needed = needed;
                PictureSize = pictureSize;
                SideBarWidth = sideBarWidth;
                TopBarHeight = topBarHeight;
                Down1 = down1;
                Down2 = down2;
                Blur = blur;
                Output = output;
            }
        }

        internal static MovieFillMode ParseMode(string? arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "off" or "0" or "false" or "none" => MovieFillMode.Off,
            "legacy" or "48x27" => MovieFillMode.Legacy,
            _ => MovieFillMode.Blur,
        };

        /// <summary>
        /// Computes the progressive downsample/blur/output sizes from the movie frame and window dimensions.
        /// Pure, for EditMode tests.
        /// </summary>
        internal static FillPlan ComputePlan(int srcWidth, int srcHeight, int windowWidth, int windowHeight)
        {
            var picture = UpscaleSettings.MovieTargetSize(windowWidth, windowHeight);
            bool needed = srcWidth > 0 && srcHeight > 0 && windowWidth > 0 && windowHeight > 0
                && MovieView.NeedsFill(windowWidth, windowHeight, picture);
            if (!needed)
                return new FillPlan(false, picture, 0, 0, Vector2Int.zero, Vector2Int.zero, Vector2Int.zero, Vector2Int.zero);

            int sideBar = Math.Max(0, (windowWidth - picture.x) / 2);
            int topBar = Math.Max(0, (windowHeight - picture.y) / 2);

            // Step 1 (1/2), capped to 960x540 preserving aspect so 4K+ movies keep the same tight GPU budget.
            int d1w = Math.Max(16, (srcWidth + 1) / 2);
            int d1h = Math.Max(16, (srcHeight + 1) / 2);
            if (d1w > MaxDown1Width || d1h > MaxDown1Height)
            {
                float scale = Math.Min((float)MaxDown1Width / d1w, (float)MaxDown1Height / d1h);
                d1w = Math.Max(16, Mathf.RoundToInt(d1w * scale));
                d1h = Math.Max(16, Mathf.RoundToInt(d1h * scale));
            }
            var down1 = new Vector2Int(d1w, d1h);
            var down2 = new Vector2Int(Math.Max(16, (d1w + 1) / 2), Math.Max(16, (d1h + 1) / 2));
            var blur = new Vector2Int(Math.Max(8, (down2.x + 1) / 2), Math.Max(8, (down2.y + 1) / 2));
            // Final displayed fill is at 1/4 source (320x180 for 720p, 480x270 for 1080p) via cubic B-spline upsample
            // from the blurred 1/8 level (160x90 / 240x135): silky smooth at 21:9/32:9 with minimal pixel cost.
            var output = down2;
            return new FillPlan(true, picture, sideBar, topBar, down1, down2, blur, output);
        }

        private static Material? ShaderMaterial
        {
            get
            {
                if (!_shaderLoaded)
                {
                    _shaderLoaded = true;
                    var shader = Resources.Load<Shader>("FfxuMovieFill");
                    if (shader != null && shader.isSupported)
                        _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                }
                return _material;
            }
        }

        internal static bool BlurShaderSupported => ShaderMaterial != null;

        /// <summary>
        /// Produces the fill texture for <paramref name="source"/> when the window needs bars, updating at most once
        /// per <paramref name="frameKey"/> (or window/source size change). Returns null when disabled or not needed.
        /// </summary>
        internal RenderTexture? Present(Texture? source, long frameKey, int windowWidth, int windowHeight,
            MovieFillMode mode, Color tint)
        {
            if (source == null || mode == MovieFillMode.Off)
            {
                if (HasAllocatedResources) ReleaseWorkingRts();
                return null;
            }

            var plan = ComputePlan(source.width, source.height, windowWidth, windowHeight);
            if (!plan.Needed)
            {
                if (HasAllocatedResources) ReleaseWorkingRts();
                return null;
            }

            RenderTexture? current = mode == MovieFillMode.Legacy ? _legacy : _output;
            if (current != null
                && ReferenceEquals(_lastSource, source)
                && _lastFrame == frameKey
                && _lastWindowW == windowWidth && _lastWindowH == windowHeight
                && _lastSrcW == source.width && _lastSrcH == source.height
                && _lastMode == mode)
            {
                return current;
            }

            RenderTexture? result = mode == MovieFillMode.Legacy || ShaderMaterial == null
                ? RunLegacy(source)
                : RunBlur(source, plan, tint);

            _lastSource = source;
            _lastFrame = frameKey;
            _lastWindowW = windowWidth;
            _lastWindowH = windowHeight;
            _lastSrcW = source.width;
            _lastSrcH = source.height;
            _lastMode = mode;
            UpdatedFrames++;
            return result;
        }

        /// <summary>Runs the fill immediately without cache check (for isolated GPU benchmarks).</summary>
        internal RenderTexture? RunDirectForBench(Texture source, int windowWidth, int windowHeight,
            MovieFillMode mode, Color tint)
        {
            if (source == null || mode == MovieFillMode.Off) return null;
            var plan = ComputePlan(source.width, source.height, windowWidth, windowHeight);
            if (!plan.Needed) return null;
            return mode == MovieFillMode.Legacy || ShaderMaterial == null
                ? RunLegacy(source)
                : RunBlur(source, plan, tint);
        }

        internal void InvalidateCache()
        {
            _lastFrame = long.MinValue;
            _lastSource = null;
        }

        private RenderTexture RunLegacy(Texture source)
        {
            ReleaseBlurRts();
            EnsureRt(ref _legacy, LegacyWidth, LegacyHeight, GraphicsFormat.R8G8B8A8_SRGB, "FFXU movie fill legacy");
            var prevActive = RenderTexture.active;
            Graphics.Blit(source, _legacy);
            RenderTexture.active = prevActive;
            return _legacy!;
        }

        private RenderTexture RunBlur(Texture source, FillPlan plan, Color tint)
        {
            ReleaseRt(ref _legacy);
            var mat = ShaderMaterial!;
            GraphicsFormat srcFmt = source.graphicsFormat;
            bool srcLinear = UpscalerResources.IsLinearSampled(srcFmt);
            // Half-float linear working targets prevent quantization and color-space darkening across blur passes.
            GraphicsFormat workFmt = SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.Render)
                ? GraphicsFormat.R16G16B16A16_SFloat
                : GraphicsFormat.R8G8B8A8_SRGB;
            GraphicsFormat outFmt = UpscalerResources.OutputFormatFor(srcFmt, needsUav: false);
            bool outIsLinear = UpscalerResources.IsLinearSampled(outFmt);

            EnsureRt(ref _down1, plan.Down1.x, plan.Down1.y, workFmt, "FFXU Movie Fill D1");
            EnsureRt(ref _down2, plan.Down2.x, plan.Down2.y, workFmt, "FFXU Movie Fill D2");
            EnsureRt(ref _blurA, plan.Blur.x, plan.Blur.y, workFmt, "FFXU Movie Fill BlurA");
            EnsureRt(ref _blurB, plan.Blur.x, plan.Blur.y, workFmt, "FFXU Movie Fill BlurB");
            EnsureRt(ref _output, plan.Output.x, plan.Output.y, outFmt, "FFXU Movie Fill Output");

            _cmd.Clear();

            // Pass 0: src -> down1 (1/2)
            RecordDown(_cmd, mat, source, source.width, source.height, _down1!, decodeSrgb: !srcLinear);
            // Pass 0: down1 -> down2 (1/4)
            RecordDown(_cmd, mat, _down1!, plan.Down1.x, plan.Down1.y, _down2!, decodeSrgb: false);
            // Pass 0: down2 -> blurA (1/8)
            RecordDown(_cmd, mat, _down2!, plan.Down2.x, plan.Down2.y, _blurA!, decodeSrgb: false);

            // Keep visual blur radius consistent as a fraction of movie height (720p, 1080p, 480p, 4K).
            float stepScale = Mathf.Clamp(plan.Blur.y / ReferenceBlurHeight, 0.75f, 2.0f);
            var blurStep = new Vector4(stepScale / plan.Blur.x, stepScale / plan.Blur.y, 0f, 0f);

            // Pass 1: horizontal 13-tap Gaussian (blurA -> blurB)
            _block.Clear();
            _block.SetTexture(IdSource, _blurA!);
            _block.SetVector(IdBlurStep, blurStep);
            _cmd.SetRenderTarget(_blurB!);
            _cmd.DrawProcedural(Matrix4x4.identity, mat, 1, MeshTopology.Triangles, 3, 1, _block);

            // Pass 2: vertical 13-tap Gaussian (blurB -> blurA)
            _block.Clear();
            _block.SetTexture(IdSource, _blurB!);
            _block.SetVector(IdBlurStep, blurStep);
            _cmd.SetRenderTarget(_blurA!);
            _cmd.DrawProcedural(Matrix4x4.identity, mat, 2, MeshTopology.Triangles, 3, 1, _block);

            // Pass 3: cubic B-spline upsample (blurA -> output) + ambient tint + subtle spatial dither
            _block.Clear();
            _block.SetTexture(IdSource, _blurA!);
            _block.SetVector(IdSourceSize, new Vector4(plan.Blur.x, plan.Blur.y, 1f / plan.Blur.x, 1f / plan.Blur.y));
            _block.SetVector(IdTint, new Vector4(tint.r, tint.g, tint.b, DitherAmplitudeLsb));
            _block.SetFloat(IdEncodeSrgb, outIsLinear ? 0f : 1f);
            _cmd.SetRenderTarget(_output!);
            _cmd.DrawProcedural(Matrix4x4.identity, mat, 3, MeshTopology.Triangles, 3, 1, _block);

            Graphics.ExecuteCommandBuffer(_cmd);
            return _output!;
        }

        private void RecordDown(CommandBuffer cmd, Material mat, Texture source, int srcW, int srcH,
            RenderTexture dst, bool decodeSrgb)
        {
            _block.Clear();
            _block.SetTexture(IdSource, source);
            _block.SetVector(IdSourceSize, new Vector4(srcW, srcH, 1f / srcW, 1f / srcH));
            _block.SetFloat(IdDecodeSrgb, decodeSrgb ? 1f : 0f);
            cmd.SetRenderTarget(dst);
            cmd.DrawProcedural(Matrix4x4.identity, mat, 0, MeshTopology.Triangles, 3, 1, _block);
        }

        private static void EnsureRt(ref RenderTexture? rt, int width, int height, GraphicsFormat format, string name)
        {
            if (rt != null && rt.width == width && rt.height == height && rt.graphicsFormat == format)
                return;
            ReleaseRt(ref rt);
            var desc = new RenderTextureDescriptor(width, height, format, 0)
            {
                msaaSamples = 1,
                useMipMap = false,
                autoGenerateMips = false,
            };
            rt = new RenderTexture(desc)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
        }

        private void ReleaseBlurRts()
        {
            ReleaseRt(ref _down1);
            ReleaseRt(ref _down2);
            ReleaseRt(ref _blurA);
            ReleaseRt(ref _blurB);
            ReleaseRt(ref _output);
        }

        internal void ReleaseWorkingRts()
        {
            ReleaseBlurRts();
            ReleaseRt(ref _legacy);
            InvalidateCache();
        }

        public void Dispose()
        {
            ReleaseWorkingRts();
            _cmd.Dispose();
        }

        private static void ReleaseRt(ref RenderTexture? rt)
        {
            if (rt == null) return;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            rt = null;
        }
    }
}
