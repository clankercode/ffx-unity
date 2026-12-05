using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Upscale
{
    /// <summary>
    /// Lazily loaded shared materials, compute shader, and LUT textures for FFXU's GPU upscalers.
    /// </summary>
    internal static class UpscalerResources
    {
        private static bool _loaded;
        private static Material _lanczos;
        private static Material _fsr1;
        private static Material _anime4k;
        private static ComputeShader _nis;
        private static Texture2D _nisCoefScale;
        private static Texture2D _nisCoefUsm;
        private static RTHandle _nisCoefScaleHandle;
        private static RTHandle _nisCoefUsmHandle;
        private static int _nisKernel = -1;

        public static readonly int IdSource = Shader.PropertyToID("_UpscaleSource");
        public static readonly int IdSourceSize = Shader.PropertyToID("_UpscaleSourceSize");
        public static readonly int IdDstSize = Shader.PropertyToID("_UpscaleDstSize");
        public static readonly int IdInputIsLinear = Shader.PropertyToID("_InputIsLinear");
        public static readonly int IdOutputIsLinear = Shader.PropertyToID("_OutputIsLinear");

        // FSR 1
        public static readonly int IdFsrEasuCon0 = Shader.PropertyToID("_FsrEasuCon0");
        public static readonly int IdFsrEasuCon1 = Shader.PropertyToID("_FsrEasuCon1");
        public static readonly int IdFsrEasuCon2 = Shader.PropertyToID("_FsrEasuCon2");
        public static readonly int IdFsrEasuCon3 = Shader.PropertyToID("_FsrEasuCon3");
        public static readonly int IdFsrRcasCon = Shader.PropertyToID("_FsrRcasCon");

        // Anime4K feature maps
        public static readonly int[] IdFeat =
        {
            Shader.PropertyToID("_Feat0"),
            Shader.PropertyToID("_Feat1"),
            Shader.PropertyToID("_Feat2"),
            Shader.PropertyToID("_Feat3"),
            Shader.PropertyToID("_Feat4"),
            Shader.PropertyToID("_Feat5"),
            Shader.PropertyToID("_Feat6"),
        };

        // NIS compute shader parameters
        public static readonly int IdNisInput = Shader.PropertyToID("_NisInput");
        public static readonly int IdNisCoefScaler = Shader.PropertyToID("_NisCoefScaler");
        public static readonly int IdNisCoefUsm = Shader.PropertyToID("_NisCoefUsm");
        public static readonly int IdNisOutput = Shader.PropertyToID("_NisOutput");
        public static readonly int IdDetectRatio = Shader.PropertyToID("_kDetectRatio");
        public static readonly int IdDetectThres = Shader.PropertyToID("_kDetectThres");
        public static readonly int IdMinContrastRatio = Shader.PropertyToID("_kMinContrastRatio");
        public static readonly int IdRatioNorm = Shader.PropertyToID("_kRatioNorm");
        public static readonly int IdContrastBoost = Shader.PropertyToID("_kContrastBoost");
        public static readonly int IdEps = Shader.PropertyToID("_kEps");
        public static readonly int IdSharpStartY = Shader.PropertyToID("_kSharpStartY");
        public static readonly int IdSharpScaleY = Shader.PropertyToID("_kSharpScaleY");
        public static readonly int IdSharpStrengthMin = Shader.PropertyToID("_kSharpStrengthMin");
        public static readonly int IdSharpStrengthScale = Shader.PropertyToID("_kSharpStrengthScale");
        public static readonly int IdSharpLimitMin = Shader.PropertyToID("_kSharpLimitMin");
        public static readonly int IdSharpLimitScale = Shader.PropertyToID("_kSharpLimitScale");
        public static readonly int IdScaleX = Shader.PropertyToID("_kScaleX");
        public static readonly int IdScaleY = Shader.PropertyToID("_kScaleY");
        public static readonly int IdSrcNormX = Shader.PropertyToID("_kSrcNormX");
        public static readonly int IdSrcNormY = Shader.PropertyToID("_kSrcNormY");
        public static readonly int IdOutputWidth = Shader.PropertyToID("_OutputWidth");
        public static readonly int IdOutputHeight = Shader.PropertyToID("_OutputHeight");

        public static Material Lanczos { get { EnsureLoaded(); return _lanczos; } }
        public static Material Fsr1 { get { EnsureLoaded(); return _fsr1; } }
        public static Material Anime4k { get { EnsureLoaded(); return _anime4k; } }
        public static ComputeShader Nis { get { EnsureLoaded(); return _nis; } }
        public static Texture2D NisCoefScale { get { EnsureLoaded(); return _nisCoefScale; } }
        public static Texture2D NisCoefUsm { get { EnsureLoaded(); return _nisCoefUsm; } }
        public static RTHandle NisCoefScaleHandle { get { EnsureLoaded(); return _nisCoefScaleHandle; } }
        public static RTHandle NisCoefUsmHandle { get { EnsureLoaded(); return _nisCoefUsmHandle; } }
        public static int NisKernel { get { EnsureLoaded(); return _nisKernel; } }

        public static bool IsSupported(UpscalerKind kind)
        {
            EnsureLoaded();
            switch (kind)
            {
                case UpscalerKind.Off:
                    return true;
                case UpscalerKind.Lanczos:
                    return _lanczos != null;
                case UpscalerKind.Fsr1:
                    return SystemInfo.graphicsShaderLevel >= 45 && _fsr1 != null;
                case UpscalerKind.Nis:
                    return SystemInfo.supportsComputeShaders && _nis != null && _nisKernel >= 0;
                case UpscalerKind.Anime4k:
                    return _anime4k != null;
                default:
                    return false;
            }
        }

        /// <summary>
        /// True when sampling <paramref name="format"/> in HLSL returns linear light values
        /// (sRGB textures are hardware-decoded to linear; float/half textures store linear directly).
        /// </summary>
        public static bool IsLinearSampled(GraphicsFormat format)
        {
            return GraphicsFormatUtility.IsSRGBFormat(format)
                || GraphicsFormatUtility.IsFloatFormat(format)
                || GraphicsFormatUtility.IsHalfFormat(format);
        }

        /// <summary>
        /// Picks a render-target format whose sampling color space matches <paramref name="sourceFormat"/>
        /// and satisfies <paramref name="needsUav"/> (compute UAV writes cannot target sRGB formats on D3D11/Vulkan).
        /// </summary>
        public static GraphicsFormat OutputFormatFor(GraphicsFormat sourceFormat, bool needsUav)
        {
            bool linear = IsLinearSampled(sourceFormat);
            if (needsUav)
                return linear ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_UNorm;
            if (GraphicsFormatUtility.IsFloatFormat(sourceFormat) || GraphicsFormatUtility.IsHalfFormat(sourceFormat))
                return GraphicsFormat.R16G16B16A16_SFloat;
            return linear ? GraphicsFormat.R8G8B8A8_SRGB : GraphicsFormat.R8G8B8A8_UNorm;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            _lanczos = LoadMaterial("FfxuUpscaleLanczos");
            _fsr1 = LoadMaterial("FfxuUpscaleFsr1");
            _anime4k = LoadMaterial("FfxuUpscaleAnime4k");
            _nis = Resources.Load<ComputeShader>("FfxuUpscaleNis");
            if (_nis != null && SystemInfo.supportsComputeShaders)
            {
                try
                {
                    _nisKernel = _nis.FindKernel("NVScaler");
                    _nisCoefScale = NisConstants.CreateCoefTexture(NisConstants.CoefScale, "FFXU NIS CoefScale");
                    _nisCoefUsm = NisConstants.CreateCoefTexture(NisConstants.CoefUsm, "FFXU NIS CoefUsm");
                    _nisCoefScaleHandle = RTHandles.Alloc(_nisCoefScale);
                    _nisCoefUsmHandle = RTHandles.Alloc(_nisCoefUsm);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"ffx: upscalers: NIS compute shader unavailable ({e.Message})");
                    _nis = null;
                    _nisKernel = -1;
                }
            }
        }

        private static Material LoadMaterial(string resourceName)
        {
            var shader = Resources.Load<Shader>(resourceName);
            if (shader == null || !shader.isSupported) return null;
            return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
    }
}
