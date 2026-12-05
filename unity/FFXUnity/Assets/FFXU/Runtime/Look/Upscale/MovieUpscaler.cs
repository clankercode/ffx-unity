using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Upscale
{
    /// <summary>
    /// GPU upscaler for full-screen movies: runs the active upscaler from VideoPlayer.texture into a display-sized
    /// RenderTexture ONCE per new decoded movie frame (not per drawn Unity frame). Zero GPU work when Off or when
    /// the movie is not being upscaled.
    /// </summary>
    public sealed class MovieUpscaler : IDisposable
    {
        private readonly CommandBuffer _cmd = new CommandBuffer { name = "FFXU Movie Upscale" };
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

        private RenderTexture _output;
        private RenderTexture _fsrIntermediate;
        private RenderTexture _anime2x;
        private readonly RenderTexture[] _animeFeats = new RenderTexture[8];

        // Cache key for "once per new movie frame" execution
        private Texture _lastSource;
        private long _lastFrame = long.MinValue;
        private uint _lastSeq = uint.MaxValue;
        private int _lastSrcW, _lastSrcH;
        private int _lastDstW, _lastDstH;
        private int _lastStateHash;
        private bool _loggedFallback;

        /// <summary>The last upscaled RenderTexture (null when Off or passthrough).</summary>
        public RenderTexture Output => _output;
        /// <summary>The last Anime4K 2x Depth-to-Space intermediate when target size is not exact 2x (self-tests).</summary>
        internal RenderTexture Anime2x => _anime2x;
        /// <summary>How many movie frames have been upscaled by this instance (for self-tests and cost checks).</summary>
        public int UpscaledFrames { get; private set; }
        /// <summary>The decoded movie frame the last upscale was made from (self-tests).</summary>
        internal long LastVideoFrame => _lastFrame;
        /// <summary>The upscaler kind actually executed for the last frame.</summary>
        public UpscalerKind LastAppliedKind { get; private set; } = UpscalerKind.Off;

        /// <summary>
        /// Returns the texture to display for the current movie frame: either <paramref name="source"/> unchanged
        /// (when Off, unsupported, or not upscaling) or a display-sized GPU-upscaled RenderTexture updated once per
        /// decoded movie frame.
        /// </summary>
        public Texture Present(Texture source, long videoFrame, uint movieSeq, int displayWidth, int displayHeight,
            UpscaleSettings settings)
        {
            if (source == null || settings == null || settings.Kind == UpscalerKind.Off)
            {
                if (_output != null) ReleaseWorkingRts();
                LastAppliedKind = UpscalerKind.Off;
                return source;
            }

            Vector2Int target = UpscalerRuntime.MovieTargetOverride.x > 0 && UpscalerRuntime.MovieTargetOverride.y > 0
                ? UpscalerRuntime.MovieTargetOverride
                : UpscaleSettings.MovieTargetSize(displayWidth, displayHeight);

            int srcW = source.width;
            int srcH = source.height;
            int dstW = target.x;
            int dstH = target.y;

            if (!UpscaleSettings.ShouldUpscale(srcW, srcH, dstW, dstH))
            {
                LastAppliedKind = UpscalerKind.Off;
                return source;
            }

            if (!UpscalerResources.IsSupported(settings.Kind))
            {
                if (!_loggedFallback)
                {
                    _loggedFallback = true;
                    Debug.LogWarning($"ffx: upscalers: {settings.ShortName} is not supported on this GPU; falling back to bilinear");
                }
                LastAppliedKind = UpscalerKind.Off;
                return source;
            }

            int stateHash = settings.StateHash();
            if (_output != null
                && ReferenceEquals(_lastSource, source)
                && _lastFrame == videoFrame
                && _lastSeq == movieSeq
                && _lastSrcW == srcW && _lastSrcH == srcH
                && _lastDstW == dstW && _lastDstH == dstH
                && _lastStateHash == stateHash)
            {
                return _output;
            }

            Run(source, srcW, srcH, dstW, dstH, settings);

            _lastSource = source;
            _lastFrame = videoFrame;
            _lastSeq = movieSeq;
            _lastSrcW = srcW;
            _lastSrcH = srcH;
            _lastDstW = dstW;
            _lastDstH = dstH;
            _lastStateHash = stateHash;
            LastAppliedKind = settings.Kind;
            UpscaledFrames++;
            return _output;
        }

        /// <summary>Forces the next Present call to re-run even on the same decoded frame (used by benchmarks).</summary>
        internal void InvalidateCache()
        {
            _lastFrame = long.MinValue;
            _lastSource = null;
        }

        /// <summary>Executes the upscaler immediately into _output (also usable directly for benchmarks).</summary>
        internal RenderTexture RunDirect(Texture source, int dstW, int dstH, UpscaleSettings settings)
        {
            if (source == null || settings == null || settings.Kind == UpscalerKind.Off) return null;
            if (!UpscalerResources.IsSupported(settings.Kind)) return null;
            Run(source, source.width, source.height, dstW, dstH, settings);
            LastAppliedKind = settings.Kind;
            UpscaledFrames++;
            return _output;
        }

        private void Run(Texture source, int srcW, int srcH, int dstW, int dstH, UpscaleSettings settings)
        {
            bool needsUav = settings.Kind == UpscalerKind.Nis;
            GraphicsFormat srcFmt = source.graphicsFormat;
            GraphicsFormat outFmt = UpscalerResources.OutputFormatFor(srcFmt, needsUav);
            bool inputLinear = UpscalerResources.IsLinearSampled(srcFmt);
            bool outputLinear = UpscalerResources.IsLinearSampled(outFmt);

            EnsureRt(ref _output, dstW, dstH, outFmt, needsUav, "FFXU Movie Upscaled");
            // Drop the working targets the chosen upscaler doesn't use (left over from an earlier setting).
            if (settings.Kind != UpscalerKind.Fsr1) ReleaseRt(ref _fsrIntermediate);
            if (settings.Kind != UpscalerKind.Anime4k)
            {
                ReleaseRt(ref _anime2x);
                for (int i = 0; i < _animeFeats.Length; i++) ReleaseRt(ref _animeFeats[i]);
            }
            else
            {
                if (!UpscaleSettings.Anime4kNeedsResample(srcW, srcH, dstW, dstH)) ReleaseRt(ref _anime2x);
                if (settings.Anime4kQuality == Anime4kVariant.Fast)
                    for (int i = 2; i < _animeFeats.Length; i++) ReleaseRt(ref _animeFeats[i]);
            }

            _cmd.Clear();
            switch (settings.Kind)
            {
                case UpscalerKind.Lanczos:
                    RecordLanczos(_cmd, source, srcW, srcH, _output, inputLinear, outputLinear);
                    break;
                case UpscalerKind.Fsr1:
                    EnsureRt(ref _fsrIntermediate, dstW, dstH, outFmt, false, "FFXU Movie FSR EASU");
                    RecordFsr1(_cmd, source, srcW, srcH, dstW, dstH, _fsrIntermediate, _output, settings.Sharpness, inputLinear, outputLinear);
                    break;
                case UpscalerKind.Nis:
                    RecordNis(_cmd, source, srcW, srcH, dstW, dstH, _output, settings.Sharpness, inputLinear, outputLinear);
                    break;
                case UpscalerKind.Anime4k:
                    RecordAnime4k(_cmd, source, srcW, srcH, dstW, dstH, _output, settings.Anime4kQuality, inputLinear, outputLinear);
                    break;
            }
            Graphics.ExecuteCommandBuffer(_cmd);
        }

        private void RecordLanczos(CommandBuffer cmd, Texture source, int srcW, int srcH, RenderTexture dst,
            bool inputLinear, bool outputLinear)
        {
            _block.Clear();
            _block.SetTexture(UpscalerResources.IdSource, source);
            _block.SetVector(UpscalerResources.IdSourceSize, new Vector4(srcW, srcH, 1f / srcW, 1f / srcH));
            _block.SetFloat(UpscalerResources.IdInputIsLinear, inputLinear ? 1f : 0f);
            _block.SetFloat(UpscalerResources.IdOutputIsLinear, outputLinear ? 1f : 0f);
            cmd.SetRenderTarget(dst);
            cmd.DrawProcedural(Matrix4x4.identity, UpscalerResources.Lanczos, 0, MeshTopology.Triangles, 3, 1, _block);
        }

        private void RecordFsr1(CommandBuffer cmd, Texture source, int srcW, int srcH, int dstW, int dstH,
            RenderTexture intermediate, RenderTexture dst, float sharpness, bool inputLinear, bool outputLinear)
        {
            UpscaleSettings.ComputeFsrEasuConstants(srcW, srcH, dstW, dstH, out var c0, out var c1, out var c2, out var c3);
            var rcasCon = UpscaleSettings.ComputeFsrRcasConstants(sharpness);
            var dstSize = new Vector4(dstW, dstH, 1f / dstW, 1f / dstH);

            // Pass 0: EASU (source -> intermediate)
            _block.Clear();
            _block.SetTexture(UpscalerResources.IdSource, source);
            _block.SetVector(UpscalerResources.IdDstSize, dstSize);
            _block.SetVector(UpscalerResources.IdFsrEasuCon0, c0);
            _block.SetVector(UpscalerResources.IdFsrEasuCon1, c1);
            _block.SetVector(UpscalerResources.IdFsrEasuCon2, c2);
            _block.SetVector(UpscalerResources.IdFsrEasuCon3, c3);
            _block.SetFloat(UpscalerResources.IdInputIsLinear, inputLinear ? 1f : 0f);
            _block.SetFloat(UpscalerResources.IdOutputIsLinear, outputLinear ? 1f : 0f);
            cmd.SetRenderTarget(intermediate);
            cmd.DrawProcedural(Matrix4x4.identity, UpscalerResources.Fsr1, 0, MeshTopology.Triangles, 3, 1, _block);

            // Pass 1: RCAS (intermediate -> dst)
            _block.Clear();
            _block.SetTexture(UpscalerResources.IdSource, intermediate);
            _block.SetVector(UpscalerResources.IdDstSize, dstSize);
            _block.SetVector(UpscalerResources.IdFsrRcasCon, rcasCon);
            cmd.SetRenderTarget(dst);
            cmd.DrawProcedural(Matrix4x4.identity, UpscalerResources.Fsr1, 1, MeshTopology.Triangles, 3, 1, _block);
        }

        private void RecordNis(CommandBuffer cmd, Texture source, int srcW, int srcH, int dstW, int dstH,
            RenderTexture dst, float sharpness, bool inputLinear, bool outputLinear)
        {
            var cs = UpscalerResources.Nis;
            int kernel = UpscalerResources.NisKernel;
            var cfg = NisConstants.Compute(srcW, srcH, dstW, dstH, sharpness);
            var groups = NisConstants.DispatchGroups(dstW, dstH);

            cmd.SetComputeFloatParam(cs, UpscalerResources.IdDetectRatio, cfg.DetectRatio);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdDetectThres, cfg.DetectThres);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdMinContrastRatio, cfg.MinContrastRatio);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdRatioNorm, cfg.RatioNorm);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdContrastBoost, cfg.ContrastBoost);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdEps, cfg.Eps);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpStartY, cfg.SharpStartY);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpScaleY, cfg.SharpScaleY);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpStrengthMin, cfg.SharpStrengthMin);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpStrengthScale, cfg.SharpStrengthScale);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpLimitMin, cfg.SharpLimitMin);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSharpLimitScale, cfg.SharpLimitScale);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdScaleX, cfg.ScaleX);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdScaleY, cfg.ScaleY);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSrcNormX, cfg.SrcNormX);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdSrcNormY, cfg.SrcNormY);
            cmd.SetComputeIntParam(cs, UpscalerResources.IdOutputWidth, cfg.OutputWidth);
            cmd.SetComputeIntParam(cs, UpscalerResources.IdOutputHeight, cfg.OutputHeight);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdInputIsLinear, inputLinear ? 1f : 0f);
            cmd.SetComputeFloatParam(cs, UpscalerResources.IdOutputIsLinear, outputLinear ? 1f : 0f);

            cmd.SetComputeTextureParam(cs, kernel, UpscalerResources.IdNisInput, source);
            cmd.SetComputeTextureParam(cs, kernel, UpscalerResources.IdNisCoefScaler, UpscalerResources.NisCoefScale);
            cmd.SetComputeTextureParam(cs, kernel, UpscalerResources.IdNisCoefUsm, UpscalerResources.NisCoefUsm);
            cmd.SetComputeTextureParam(cs, kernel, UpscalerResources.IdNisOutput, dst);
            cmd.DispatchCompute(cs, kernel, groups.x, groups.y, 1);
        }

        private void RecordAnime4k(CommandBuffer cmd, Texture source, int srcW, int srcH, int dstW, int dstH,
            RenderTexture dst, Anime4kVariant variant, bool inputLinear, bool outputLinear)
        {
            var mat = UpscalerResources.Anime4k;
            var srcSize = new Vector4(srcW, srcH, 1f / srcW, 1f / srcH);
            RenderTexture convLast;

            if (variant == Anime4kVariant.Fast)
            {
                EnsureRt(ref _animeFeats[0], srcW, srcH, GraphicsFormat.R16G16B16A16_SFloat, false, "FFXU A4K S0");
                EnsureRt(ref _animeFeats[1], srcW, srcH, GraphicsFormat.R16G16B16A16_SFloat, false, "FFXU A4K S1");

                // Pass 0: S_Conv0 (source -> feat[0])
                DrawAnimeConv(cmd, mat, 0, source, null, _animeFeats[0], srcSize, inputLinear);
                // Pass 1: S_Conv1 (feat[0] -> feat[1])
                DrawAnimeConv(cmd, mat, 1, null, _animeFeats[0], _animeFeats[1], srcSize, inputLinear);
                // Pass 2: S_Conv2 (feat[1] -> feat[0])
                DrawAnimeConv(cmd, mat, 2, null, _animeFeats[1], _animeFeats[0], srcSize, inputLinear);
                // Pass 3: S_Conv3 (feat[0] -> feat[1])
                DrawAnimeConv(cmd, mat, 3, null, _animeFeats[0], _animeFeats[1], srcSize, inputLinear);
                convLast = _animeFeats[1];
            }
            else
            {
                for (int i = 0; i < 8; i++)
                    EnsureRt(ref _animeFeats[i], srcW, srcH, GraphicsFormat.R16G16B16A16_SFloat, false, AnimeMNames[i]);

                // Pass 4: M_Conv0 (source -> feat[0])
                DrawAnimeConv(cmd, mat, 4, source, null, _animeFeats[0], srcSize, inputLinear);
                // Passes 5..10: M_Conv1..6 (feat[k-1] -> feat[k])
                for (int k = 1; k <= 6; k++)
                    DrawAnimeConv(cmd, mat, 4 + k, null, _animeFeats[k - 1], _animeFeats[k], srcSize, inputLinear);

                // Pass 11: M_Conv7 (1x1 dense over feat[0..6] -> feat[7])
                _block.Clear();
                for (int k = 0; k < 7; k++)
                    _block.SetTexture(UpscalerResources.IdFeat[k], _animeFeats[k]);
                cmd.SetRenderTarget(_animeFeats[7]);
                cmd.DrawProcedural(Matrix4x4.identity, mat, 11, MeshTopology.Triangles, 3, 1, _block);
                convLast = _animeFeats[7];
            }

            // Pass 12: Depth-to-Space 2x
            bool needsResample = UpscaleSettings.Anime4kNeedsResample(srcW, srcH, dstW, dstH);
            RenderTexture d2sTarget = dst;
            if (needsResample)
            {
                EnsureRt(ref _anime2x, srcW * 2, srcH * 2, dst.graphicsFormat, false, "FFXU A4K 2x");
                d2sTarget = _anime2x;
            }

            _block.Clear();
            _block.SetTexture(UpscalerResources.IdSource, source);
            _block.SetTexture(UpscalerResources.IdFeat[0], convLast);
            _block.SetVector(UpscalerResources.IdSourceSize, srcSize);
            _block.SetFloat(UpscalerResources.IdInputIsLinear, inputLinear ? 1f : 0f);
            _block.SetFloat(UpscalerResources.IdOutputIsLinear, outputLinear ? 1f : 0f);
            cmd.SetRenderTarget(d2sTarget);
            cmd.DrawProcedural(Matrix4x4.identity, mat, 12, MeshTopology.Triangles, 3, 1, _block);

            if (needsResample)
            {
                // Resample 2x -> dst with Lanczos-2 + anti-ringing so CNN edge detail is preserved (plain bilinear blurs ~half of it away).
                if (UpscalerResources.Lanczos != null)
                {
                    RecordLanczos(cmd, d2sTarget, srcW * 2, srcH * 2, dst, outputLinear, outputLinear);
                }
                else
                {
                    _block.Clear();
                    _block.SetTexture(UpscalerResources.IdSource, d2sTarget);
                    cmd.SetRenderTarget(dst);
                    cmd.DrawProcedural(Matrix4x4.identity, mat, 13, MeshTopology.Triangles, 3, 1, _block);
                }
            }
        }

        private static readonly string[] AnimeMNames =
        {
            "FFXU A4K M0", "FFXU A4K M1", "FFXU A4K M2", "FFXU A4K M3",
            "FFXU A4K M4", "FFXU A4K M5", "FFXU A4K M6", "FFXU A4K M7",
        };

        private void DrawAnimeConv(CommandBuffer cmd, Material mat, int pass, Texture srcRgb, RenderTexture featIn,
            RenderTexture featOut, Vector4 srcSize, bool inputLinear)
        {
            _block.Clear();
            if (srcRgb != null)
            {
                _block.SetTexture(UpscalerResources.IdSource, srcRgb);
                _block.SetFloat(UpscalerResources.IdInputIsLinear, inputLinear ? 1f : 0f);
            }
            if (featIn != null)
                _block.SetTexture(UpscalerResources.IdFeat[0], featIn);
            _block.SetVector(UpscalerResources.IdSourceSize, srcSize);
            cmd.SetRenderTarget(featOut);
            cmd.DrawProcedural(Matrix4x4.identity, mat, pass, MeshTopology.Triangles, 3, 1, _block);
        }

        private static void EnsureRt(ref RenderTexture rt, int width, int height, GraphicsFormat format, bool randomWrite, string name)
        {
            if (rt != null
                && rt.width == width
                && rt.height == height
                && rt.graphicsFormat == format
                && rt.enableRandomWrite == randomWrite)
                return;

            if (rt != null)
            {
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
            var desc = new RenderTextureDescriptor(width, height, format, 0)
            {
                enableRandomWrite = randomWrite,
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

        public void ReleaseWorkingRts()
        {
            ReleaseRt(ref _output);
            ReleaseRt(ref _fsrIntermediate);
            ReleaseRt(ref _anime2x);
            for (int i = 0; i < _animeFeats.Length; i++)
                ReleaseRt(ref _animeFeats[i]);
            InvalidateCache();
        }

        public void Dispose()
        {
            ReleaseWorkingRts();
            _cmd.Dispose();
        }

        private static void ReleaseRt(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            rt = null;
        }
    }
}
