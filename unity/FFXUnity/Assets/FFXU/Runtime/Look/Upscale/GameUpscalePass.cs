using FFXU.Runtime;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.Upscale
{
    /// <summary>
    /// Full-screen URP RenderGraph upscaling pass for the 3D/2D game when Render scale is below 100%
    /// and Settings › Graphics › Upscalers › Apply to is "Movies and the game".
    /// Runs at AfterRenderingPostProcessing + 1 (right before URP's FinalBlitPass), leaving ClassicCamera's
    /// renderPostProcessing = false and UI Toolkit at full native resolution.
    /// At Render scale 100% (or when MoviesOnly / Off), this pass is inactive and changes zero pixels.
    /// </summary>
    public sealed class GameUpscalePass : ScriptableRenderPass
    {
        private static GameUpscalePass _instance;
        private static bool _registered;

        /// <summary>Total frames where the game upscaler actually executed (for self-tests/verification).</summary>
        public static int UpscaledFrames { get; private set; }
        /// <summary>Last source size upscaled by the game pass.</summary>
        public static Vector2Int LastSourceSize { get; private set; }
        /// <summary>Last destination size upscaled by the game pass.</summary>
        public static Vector2Int LastDestinationSize { get; private set; }
        /// <summary>Last upscaler kind executed by the game pass.</summary>
        public static UpscalerKind LastAppliedKind { get; private set; } = UpscalerKind.Off;
        /// <summary>One-shot capture flag (set by UpscalerSelfTest to save the pre-upscale source texture).</summary>
        internal static bool CaptureNextSource;
        /// <summary>Captured pre-upscale cameraColor texture from the last CaptureNextSource request.</summary>
        internal static RenderTexture CapturedSource { get; private set; }
        private static RTHandle _capturedSourceHandle;

        internal static void ReleaseCapturedSource()
        {
            if (_capturedSourceHandle != null)
            {
                _capturedSourceHandle.Release();
                _capturedSourceHandle = null;
            }
            if (CapturedSource != null)
            {
                CapturedSource.Release();
                Object.Destroy(CapturedSource);
                CapturedSource = null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            UpscalerRuntime.Changed -= OnSettingsChanged;
            UpscalerRuntime.Changed += OnSettingsChanged;
            Sync(UpscalerRuntime.Effective);
        }

        private static void OnSettingsChanged(UpscaleSettings settings) => Sync(settings);

        /// <summary>Adds or removes the pass from LookPasses based on whether game upscaling is enabled.</summary>
        public static void Sync(UpscaleSettings settings)
        {
            bool want = settings != null && settings.AppliesToGame;
            if (want)
            {
                _instance ??= new GameUpscalePass();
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
                LastAppliedKind = UpscalerKind.Off;
            }
        }

        public GameUpscalePass()
        {
            // Runs after ClassicPost.DecodePass and other AfterRenderingPostProcessing passes, before FinalBlitPass.
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPostProcessing + 1);
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var settings = UpscalerRuntime.Effective;
            if (!settings.AppliesToGame || !UpscalerResources.IsSupported(settings.Kind)) return;

            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var source = resources.cameraColor;
            if (!source.IsValid()) return;

            var srcInfo = graph.GetRenderTargetInfo(source);
            int srcW = srcInfo.width;
            int srcH = srcInfo.height;
            int dstW = cameraData.camera != null ? cameraData.camera.pixelWidth : Screen.width;
            int dstH = cameraData.camera != null ? cameraData.camera.pixelHeight : Screen.height;

            // Lane B395: 2D screens (no 3D map) stay at native resolution. The pass stays registered when the
            // setting applies to the game, so a later 3D room upscales without waiting for a settings change.
            var world = StateView3D.Instance;
            bool has3d = world != null && world.Has3dMap;
            if (UpscaleSettings.SkipGameUpscale(has3d))
            {
                NoteProbe(srcW, srcH, dstW, dstH, false);
                return;
            }

            if (!UpscaleSettings.ShouldUpscale(srcW, srcH, dstW, dstH))
            {
                NoteProbe(srcW, srcH, dstW, dstH, false);
                return;
            }

            bool needsUav = settings.Kind == UpscalerKind.Nis;
            GraphicsFormat srcFmt = srcInfo.format;
            GraphicsFormat outFmt = UpscalerResources.OutputFormatFor(srcFmt, needsUav);
            bool inputLinear = UpscalerResources.IsLinearSampled(srcFmt);
            bool outputLinear = UpscalerResources.IsLinearSampled(outFmt);

            if (CaptureNextSource)
            {
                CaptureNextSource = false;
                RecordSourceCapture(graph, source, srcW, srcH, srcFmt);
            }

            var dst = graph.CreateTexture(new TextureDesc(dstW, dstH)
            {
                colorFormat = outFmt,
                enableRandomWrite = needsUav,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = false,
                name = "FFXU Game Upscaled",
            });

            switch (settings.Kind)
            {
                case UpscalerKind.Lanczos:
                    RecordLanczos(graph, source, dst, srcW, srcH, inputLinear, outputLinear);
                    break;
                case UpscalerKind.Fsr1:
                    RecordFsr1(graph, source, dst, srcW, srcH, dstW, dstH, outFmt, settings.Sharpness, inputLinear, outputLinear);
                    break;
                case UpscalerKind.Nis:
                    RecordNis(graph, source, dst, srcW, srcH, dstW, dstH, settings.Sharpness, inputLinear, outputLinear);
                    break;
                case UpscalerKind.Anime4k:
                    RecordAnime4k(graph, source, dst, srcW, srcH, dstW, dstH, outFmt, settings.Anime4kQuality, inputLinear, outputLinear);
                    break;
                default:
                    return;
            }

            resources.cameraColor = dst;
            LastSourceSize = new Vector2Int(srcW, srcH);
            LastDestinationSize = new Vector2Int(dstW, dstH);
            LastAppliedKind = settings.Kind;
            UpscaledFrames++;
            NoteProbe(srcW, srcH, dstW, dstH, true);
        }

        /// <summary>Lane B395: <c>--upscale-probe</c> logs the upscaler's active state once a second.</summary>
        private static double _probeAt;
        private static void NoteProbe(int srcW, int srcH, int dstW, int dstH, bool ran)
        {
            if (!GameSettings.Flag("upscale-probe")) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _probeAt) return;
            _probeAt = now + 1.0;
            var world = StateView3D.Instance;
            var s = GameHost.Instance != null ? GameHost.Instance.View.Current : null;
            int map = s != null ? s.World.Map : -1;
            bool has3d = world != null && world.Has3dMap;
            var eff = UpscalerRuntime.Effective;
            Debug.Log("ffx upscale probe: map " + map + " has3d " + has3d + " kind " + eff.Kind
                + " scope " + (eff.AppliesToGame ? "game" : "movies") + " ran " + ran
                + " src " + srcW + "x" + srcH + " dst " + dstW + "x" + dstH + " frames " + UpscaledFrames);
        }

        private static void RecordLanczos(RenderGraph graph, TextureHandle source, TextureHandle dst,
            int srcW, int srcH, bool inputLinear, bool outputLinear)
        {
            using var builder = graph.AddRasterRenderPass<LanczosData>("FFXU Upscale Lanczos", out var d);
            d.Material = UpscalerResources.Lanczos;
            d.Block ??= new MaterialPropertyBlock();
            d.Source = source;
            d.SourceSize = new Vector4(srcW, srcH, 1f / srcW, 1f / srcH);
            d.InputLinear = inputLinear ? 1f : 0f;
            d.OutputLinear = outputLinear ? 1f : 0f;
            builder.UseTexture(source, AccessFlags.Read);
            builder.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (LanczosData p, RasterGraphContext ctx) =>
            {
                p.Block.Clear();
                p.Block.SetTexture(UpscalerResources.IdSource, p.Source);
                p.Block.SetVector(UpscalerResources.IdSourceSize, p.SourceSize);
                p.Block.SetFloat(UpscalerResources.IdInputIsLinear, p.InputLinear);
                p.Block.SetFloat(UpscalerResources.IdOutputIsLinear, p.OutputLinear);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 0, MeshTopology.Triangles, 3, 1, p.Block);
            });
        }

        private static void RecordFsr1(RenderGraph graph, TextureHandle source, TextureHandle dst,
            int srcW, int srcH, int dstW, int dstH, GraphicsFormat outFmt, float sharpness,
            bool inputLinear, bool outputLinear)
        {
            var intermediate = graph.CreateTexture(new TextureDesc(dstW, dstH)
            {
                colorFormat = outFmt,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = false,
                name = "FFXU Game FSR EASU",
            });

            UpscaleSettings.ComputeFsrEasuConstants(srcW, srcH, dstW, dstH, out var c0, out var c1, out var c2, out var c3);
            var rcasCon = UpscaleSettings.ComputeFsrRcasConstants(sharpness);
            var dstSize = new Vector4(dstW, dstH, 1f / dstW, 1f / dstH);

            using (var easu = graph.AddRasterRenderPass<FsrEasuData>("FFXU Upscale FSR1 EASU", out var d))
            {
                d.Material = UpscalerResources.Fsr1;
                d.Block ??= new MaterialPropertyBlock();
                d.Source = source;
                d.DstSize = dstSize;
                d.Con0 = c0; d.Con1 = c1; d.Con2 = c2; d.Con3 = c3;
                d.InputLinear = inputLinear ? 1f : 0f;
                d.OutputLinear = outputLinear ? 1f : 0f;
                easu.UseTexture(source, AccessFlags.Read);
                easu.SetRenderAttachment(intermediate, 0, AccessFlags.WriteAll);
                easu.SetRenderFunc(static (FsrEasuData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(UpscalerResources.IdSource, p.Source);
                    p.Block.SetVector(UpscalerResources.IdDstSize, p.DstSize);
                    p.Block.SetVector(UpscalerResources.IdFsrEasuCon0, p.Con0);
                    p.Block.SetVector(UpscalerResources.IdFsrEasuCon1, p.Con1);
                    p.Block.SetVector(UpscalerResources.IdFsrEasuCon2, p.Con2);
                    p.Block.SetVector(UpscalerResources.IdFsrEasuCon3, p.Con3);
                    p.Block.SetFloat(UpscalerResources.IdInputIsLinear, p.InputLinear);
                    p.Block.SetFloat(UpscalerResources.IdOutputIsLinear, p.OutputLinear);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 0, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }

            using (var rcas = graph.AddRasterRenderPass<FsrRcasData>("FFXU Upscale FSR1 RCAS", out var d))
            {
                d.Material = UpscalerResources.Fsr1;
                d.Block ??= new MaterialPropertyBlock();
                d.Source = intermediate;
                d.DstSize = dstSize;
                d.RcasCon = rcasCon;
                rcas.UseTexture(intermediate, AccessFlags.Read);
                rcas.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
                rcas.SetRenderFunc(static (FsrRcasData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(UpscalerResources.IdSource, p.Source);
                    p.Block.SetVector(UpscalerResources.IdDstSize, p.DstSize);
                    p.Block.SetVector(UpscalerResources.IdFsrRcasCon, p.RcasCon);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 1, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }
        }

        private static void RecordNis(RenderGraph graph, TextureHandle source, TextureHandle dst,
            int srcW, int srcH, int dstW, int dstH, float sharpness, bool inputLinear, bool outputLinear)
        {
            var coefScale = graph.ImportTexture(UpscalerResources.NisCoefScaleHandle);
            var coefUsm = graph.ImportTexture(UpscalerResources.NisCoefUsmHandle);

            using var builder = graph.AddComputePass<NisData>("FFXU Upscale NIS", out var d);
            d.Compute = UpscalerResources.Nis;
            d.Kernel = UpscalerResources.NisKernel;
            d.Source = source;
            d.CoefScale = coefScale;
            d.CoefUsm = coefUsm;
            d.Output = dst;
            d.Config = NisConstants.Compute(srcW, srcH, dstW, dstH, sharpness);
            d.Groups = NisConstants.DispatchGroups(dstW, dstH);
            d.InputLinear = inputLinear ? 1f : 0f;
            d.OutputLinear = outputLinear ? 1f : 0f;
            builder.UseTexture(source, AccessFlags.Read);
            builder.UseTexture(coefScale, AccessFlags.Read);
            builder.UseTexture(coefUsm, AccessFlags.Read);
            builder.UseTexture(dst, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (NisData p, ComputeGraphContext ctx) =>
            {
                var cs = p.Compute;
                int k = p.Kernel;
                var c = p.Config;
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdDetectRatio, c.DetectRatio);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdDetectThres, c.DetectThres);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdMinContrastRatio, c.MinContrastRatio);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdRatioNorm, c.RatioNorm);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdContrastBoost, c.ContrastBoost);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdEps, c.Eps);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpStartY, c.SharpStartY);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpScaleY, c.SharpScaleY);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpStrengthMin, c.SharpStrengthMin);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpStrengthScale, c.SharpStrengthScale);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpLimitMin, c.SharpLimitMin);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpLimitScale, c.SharpLimitScale);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdScaleX, c.ScaleX);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdScaleY, c.ScaleY);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSrcNormX, c.SrcNormX);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdSrcNormY, c.SrcNormY);
                ctx.cmd.SetComputeIntParam(cs, UpscalerResources.IdOutputWidth, c.OutputWidth);
                ctx.cmd.SetComputeIntParam(cs, UpscalerResources.IdOutputHeight, c.OutputHeight);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdInputIsLinear, p.InputLinear);
                ctx.cmd.SetComputeFloatParam(cs, UpscalerResources.IdOutputIsLinear, p.OutputLinear);
                ctx.cmd.SetComputeTextureParam(cs, k, UpscalerResources.IdNisInput, p.Source);
                ctx.cmd.SetComputeTextureParam(cs, k, UpscalerResources.IdNisCoefScaler, p.CoefScale);
                ctx.cmd.SetComputeTextureParam(cs, k, UpscalerResources.IdNisCoefUsm, p.CoefUsm);
                ctx.cmd.SetComputeTextureParam(cs, k, UpscalerResources.IdNisOutput, p.Output);
                ctx.cmd.DispatchCompute(cs, k, p.Groups.x, p.Groups.y, 1);
            });
        }

        private static readonly string[] FeatNames =
        {
            "FFXU Game A4K F0", "FFXU Game A4K F1", "FFXU Game A4K F2", "FFXU Game A4K F3",
            "FFXU Game A4K F4", "FFXU Game A4K F5", "FFXU Game A4K F6", "FFXU Game A4K Last",
        };

        private static TextureHandle CreateFeatureTex(RenderGraph graph, int w, int h, string name)
        {
            return graph.CreateTexture(new TextureDesc(w, h)
            {
                colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = false,
                name = name,
            });
        }

        private static void RecordAnime4k(RenderGraph graph, TextureHandle source, TextureHandle dst,
            int srcW, int srcH, int dstW, int dstH, GraphicsFormat outFmt, Anime4kVariant variant,
            bool inputLinear, bool outputLinear)
        {
            var mat = UpscalerResources.Anime4k;
            var srcSize = new Vector4(srcW, srcH, 1f / srcW, 1f / srcH);
            TextureHandle convLast;

            if (variant == Anime4kVariant.Fast)
            {
                var f0 = CreateFeatureTex(graph, srcW, srcH, FeatNames[0]);
                var f1 = CreateFeatureTex(graph, srcW, srcH, FeatNames[1]);
                var f2 = CreateFeatureTex(graph, srcW, srcH, FeatNames[2]);
                var f3 = CreateFeatureTex(graph, srcW, srcH, FeatNames[7]);
                AddAnimeConv(graph, "FFXU A4K S0", mat, 0, source, TextureHandle.nullHandle, f0, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K S1", mat, 1, TextureHandle.nullHandle, f0, f1, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K S2", mat, 2, TextureHandle.nullHandle, f1, f2, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K S3", mat, 3, TextureHandle.nullHandle, f2, f3, srcSize, inputLinear);
                convLast = f3;
            }
            else
            {
                var f0 = CreateFeatureTex(graph, srcW, srcH, FeatNames[0]);
                var f1 = CreateFeatureTex(graph, srcW, srcH, FeatNames[1]);
                var f2 = CreateFeatureTex(graph, srcW, srcH, FeatNames[2]);
                var f3 = CreateFeatureTex(graph, srcW, srcH, FeatNames[3]);
                var f4 = CreateFeatureTex(graph, srcW, srcH, FeatNames[4]);
                var f5 = CreateFeatureTex(graph, srcW, srcH, FeatNames[5]);
                var f6 = CreateFeatureTex(graph, srcW, srcH, FeatNames[6]);
                var fLast = CreateFeatureTex(graph, srcW, srcH, FeatNames[7]);

                AddAnimeConv(graph, "FFXU A4K M0", mat, 4, source, TextureHandle.nullHandle, f0, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K M1", mat, 5, TextureHandle.nullHandle, f0, f1, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K M2", mat, 6, TextureHandle.nullHandle, f1, f2, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K M3", mat, 7, TextureHandle.nullHandle, f2, f3, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K M4", mat, 8, TextureHandle.nullHandle, f3, f4, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K M5", mat, 9, TextureHandle.nullHandle, f4, f5, srcSize, inputLinear);
                AddAnimeConv(graph, "FFXU A4K M6", mat, 10, TextureHandle.nullHandle, f5, f6, srcSize, inputLinear);

                using (var dense = graph.AddRasterRenderPass<AnimeDenseData>("FFXU A4K M7 Dense", out var d))
                {
                    d.Material = mat;
                    d.Block ??= new MaterialPropertyBlock();
                    d.F0 = f0; d.F1 = f1; d.F2 = f2; d.F3 = f3; d.F4 = f4; d.F5 = f5; d.F6 = f6;
                    dense.UseTexture(f0, AccessFlags.Read);
                    dense.UseTexture(f1, AccessFlags.Read);
                    dense.UseTexture(f2, AccessFlags.Read);
                    dense.UseTexture(f3, AccessFlags.Read);
                    dense.UseTexture(f4, AccessFlags.Read);
                    dense.UseTexture(f5, AccessFlags.Read);
                    dense.UseTexture(f6, AccessFlags.Read);
                    dense.SetRenderAttachment(fLast, 0, AccessFlags.WriteAll);
                    dense.SetRenderFunc(static (AnimeDenseData p, RasterGraphContext ctx) =>
                    {
                        p.Block.Clear();
                        p.Block.SetTexture(UpscalerResources.IdFeat[0], p.F0);
                        p.Block.SetTexture(UpscalerResources.IdFeat[1], p.F1);
                        p.Block.SetTexture(UpscalerResources.IdFeat[2], p.F2);
                        p.Block.SetTexture(UpscalerResources.IdFeat[3], p.F3);
                        p.Block.SetTexture(UpscalerResources.IdFeat[4], p.F4);
                        p.Block.SetTexture(UpscalerResources.IdFeat[5], p.F5);
                        p.Block.SetTexture(UpscalerResources.IdFeat[6], p.F6);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 11, MeshTopology.Triangles, 3, 1, p.Block);
                    });
                }
                convLast = fLast;
            }

            bool needsResample = UpscaleSettings.Anime4kNeedsResample(srcW, srcH, dstW, dstH);
            TextureHandle d2sTarget = !needsResample ? dst : graph.CreateTexture(new TextureDesc(srcW * 2, srcH * 2)
            {
                colorFormat = outFmt,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = false,
                name = "FFXU Game A4K 2x",
            });

            using (var d2s = graph.AddRasterRenderPass<AnimeD2SData>("FFXU A4K DepthToSpace", out var d))
            {
                d.Material = mat;
                d.Block ??= new MaterialPropertyBlock();
                d.Source = source;
                d.ConvLast = convLast;
                d.SourceSize = srcSize;
                d.InputLinear = inputLinear ? 1f : 0f;
                d.OutputLinear = outputLinear ? 1f : 0f;
                d2s.UseTexture(source, AccessFlags.Read);
                d2s.UseTexture(convLast, AccessFlags.Read);
                d2s.SetRenderAttachment(d2sTarget, 0, AccessFlags.WriteAll);
                d2s.SetRenderFunc(static (AnimeD2SData p, RasterGraphContext ctx) =>
                {
                    p.Block.Clear();
                    p.Block.SetTexture(UpscalerResources.IdSource, p.Source);
                    p.Block.SetTexture(UpscalerResources.IdFeat[0], p.ConvLast);
                    p.Block.SetVector(UpscalerResources.IdSourceSize, p.SourceSize);
                    p.Block.SetFloat(UpscalerResources.IdInputIsLinear, p.InputLinear);
                    p.Block.SetFloat(UpscalerResources.IdOutputIsLinear, p.OutputLinear);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 12, MeshTopology.Triangles, 3, 1, p.Block);
                });
            }

            if (needsResample)
            {
                // Resample 2x -> dst with Lanczos-2 + anti-ringing so CNN edge detail is preserved (plain bilinear blurs ~half of it away).
                if (UpscalerResources.Lanczos != null)
                {
                    RecordLanczos(graph, d2sTarget, dst, srcW * 2, srcH * 2, outputLinear, outputLinear);
                }
                else
                {
                    using var resample = graph.AddRasterRenderPass<ResampleData>("FFXU A4K Resample", out var d);
                    d.Material = mat;
                    d.Block ??= new MaterialPropertyBlock();
                    d.Source = d2sTarget;
                    resample.UseTexture(d2sTarget, AccessFlags.Read);
                    resample.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
                    resample.SetRenderFunc(static (ResampleData p, RasterGraphContext ctx) =>
                    {
                        p.Block.Clear();
                        p.Block.SetTexture(UpscalerResources.IdSource, p.Source);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 13, MeshTopology.Triangles, 3, 1, p.Block);
                    });
                }
            }
        }

        private static void AddAnimeConv(RenderGraph graph, string name, Material mat, int pass,
            TextureHandle srcRgb, TextureHandle featIn, TextureHandle featOut, Vector4 srcSize, bool inputLinear)
        {
            using var builder = graph.AddRasterRenderPass<AnimeConvData>(name, out var d);
            d.Material = mat;
            d.Pass = pass;
            d.Block ??= new MaterialPropertyBlock();
            d.SrcRgb = srcRgb;
            d.FeatIn = featIn;
            d.SourceSize = srcSize;
            d.InputLinear = inputLinear ? 1f : 0f;
            if (srcRgb.IsValid()) builder.UseTexture(srcRgb, AccessFlags.Read);
            if (featIn.IsValid()) builder.UseTexture(featIn, AccessFlags.Read);
            builder.SetRenderAttachment(featOut, 0, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (AnimeConvData p, RasterGraphContext ctx) =>
            {
                p.Block.Clear();
                if (p.SrcRgb.IsValid())
                {
                    p.Block.SetTexture(UpscalerResources.IdSource, p.SrcRgb);
                    p.Block.SetFloat(UpscalerResources.IdInputIsLinear, p.InputLinear);
                }
                if (p.FeatIn.IsValid())
                    p.Block.SetTexture(UpscalerResources.IdFeat[0], p.FeatIn);
                p.Block.SetVector(UpscalerResources.IdSourceSize, p.SourceSize);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, p.Pass, MeshTopology.Triangles, 3, 1, p.Block);
            });
        }

        private static void RecordSourceCapture(RenderGraph graph, TextureHandle source, int srcW, int srcH, GraphicsFormat srcFmt)
        {
            if (CapturedSource == null || CapturedSource.width != srcW || CapturedSource.height != srcH || CapturedSource.graphicsFormat != srcFmt)
            {
                ReleaseCapturedSource();
                var desc = new RenderTextureDescriptor(srcW, srcH, srcFmt, 0)
                {
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                };
                CapturedSource = new RenderTexture(desc)
                {
                    name = "FFXU Game Upscale Source Capture",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                CapturedSource.Create();
                _capturedSourceHandle = RTHandles.Alloc(CapturedSource);
            }

            var target = graph.ImportTexture(_capturedSourceHandle);
            using var pass = graph.AddRasterRenderPass<SourceCaptureData>("FFXU Upscale Source Capture", out var d);
            d.Source = source;
            pass.UseTexture(source, AccessFlags.Read);
            pass.SetRenderAttachment(target, 0, AccessFlags.WriteAll);
            pass.SetRenderFunc(static (SourceCaptureData p, RasterGraphContext ctx) =>
            {
                Blitter.BlitTexture(ctx.cmd, p.Source, new Vector4(1f, 1f, 0f, 0f), 0, false);
            });
        }

        private sealed class SourceCaptureData
        {
            public TextureHandle Source;
        }

        private sealed class LanczosData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source;
            public Vector4 SourceSize;
            public float InputLinear, OutputLinear;
        }

        private sealed class FsrEasuData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source;
            public Vector4 DstSize, Con0, Con1, Con2, Con3;
            public float InputLinear, OutputLinear;
        }

        private sealed class FsrRcasData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source;
            public Vector4 DstSize, RcasCon;
        }

        private sealed class NisData
        {
            public ComputeShader Compute;
            public int Kernel;
            public TextureHandle Source, CoefScale, CoefUsm, Output;
            public NisConstants Config;
            public Vector2Int Groups;
            public float InputLinear, OutputLinear;
        }

        private sealed class AnimeConvData
        {
            public Material Material;
            public int Pass;
            public MaterialPropertyBlock Block;
            public TextureHandle SrcRgb, FeatIn;
            public Vector4 SourceSize;
            public float InputLinear;
        }

        private sealed class AnimeDenseData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle F0, F1, F2, F3, F4, F5, F6;
        }

        private sealed class AnimeD2SData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source, ConvLast;
            public Vector4 SourceSize;
            public float InputLinear, OutputLinear;
        }

        private sealed class ResampleData
        {
            public Material Material;
            public MaterialPropertyBlock Block;
            public TextureHandle Source;
        }
    }
}
