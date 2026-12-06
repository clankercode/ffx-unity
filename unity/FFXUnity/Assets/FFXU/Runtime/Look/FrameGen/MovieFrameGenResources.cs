#nullable enable
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FFXU.Runtime.Looks.FrameGen
{
    /// <summary>
    /// Lazily loaded compute shaders, kernel indices, shader property IDs, and UAV format selection
    /// for AMD FSR 3 movie optical flow and frame interpolation.
    /// </summary>
    internal static class MovieFrameGenResources
    {
        private static bool _formatsChecked;
        private static bool _loaded;
        private static bool _colorUavSupported;
        private static bool? _testSupportedOverride;
        private static ComputeShader? _opticalFlow;
        private static ComputeShader? _interpolate;

        // Optical Flow kernels
        public static int KPrepareLuma = -1;
        public static int KDownsampleLuma2x = -1;
        public static int KClearScdBuffers = -1;
        public static int KGenerateScdHistogram = -1;
        public static int KComputeScdDivergence = -1;
        public static int KComputeLumaMad = -1;
        public static int KComputeOpticalFlowV5 = -1;
        public static int KFilterOpticalFlowV5 = -1;
        public static int KScaleOpticalFlowV5 = -1;

        // Frame Interpolation kernels
        public static int KClearVectorField = -1;
        public static int KComputeOfVectorField = -1;
        public static int KResolveOfField = -1;
        public static int KInterpolateFrame = -1;

        // Formats chosen once based on device UAV support
        public static GraphicsFormat LumaFormat { get; private set; } = GraphicsFormat.None;
        public static GraphicsFormat FlowFormat { get; private set; } = GraphicsFormat.None;
        public static GraphicsFormat MidFlowFormat { get; private set; } = GraphicsFormat.None;
        public static GraphicsFormat FieldUintFormat { get; private set; } = GraphicsFormat.None;

        // Optical flow shader property IDs
        public static readonly int IdInputSize = Shader.PropertyToID("_InputSize");
        public static readonly int IdLumaSize = Shader.PropertyToID("_LumaSize");
        public static readonly int IdNextLumaSize = Shader.PropertyToID("_NextLumaSize");
        public static readonly int IdOfSize = Shader.PropertyToID("_OfSize");
        public static readonly int IdCoarseOfSize = Shader.PropertyToID("_CoarseOfSize");
        public static readonly int IdPyramidLevel = Shader.PropertyToID("_PyramidLevel");
        public static readonly int IdPyramidLevelCount = Shader.PropertyToID("_PyramidLevelCount");
        public static readonly int IdFrameIndex = Shader.PropertyToID("_FrameIndex");
        public static readonly int IdInputIsLinear = Shader.PropertyToID("_InputIsLinear");
        public static readonly int IdOutputIsLinear = Shader.PropertyToID("_OutputIsLinear");
        public static readonly int IdScdThreshold = Shader.PropertyToID("_ScdThreshold");
        public static readonly int IdMadThreshold = Shader.PropertyToID("_MadThreshold");
        public static readonly int IdScdMadMinThreshold = Shader.PropertyToID("_ScdMadMinThreshold");

        public static readonly int IdInputColor = Shader.PropertyToID("_InputColor");
        public static readonly int IdLumaCurr = Shader.PropertyToID("_LumaCurr");
        public static readonly int IdLumaPrev = Shader.PropertyToID("_LumaPrev");
        public static readonly int IdLumaOut = Shader.PropertyToID("_LumaOut");
        public static readonly int IdFlowIn = Shader.PropertyToID("_FlowIn");
        public static readonly int IdFlowOut = Shader.PropertyToID("_FlowOut");
        public static readonly int IdScdHistogram = Shader.PropertyToID("_ScdHistogram");
        public static readonly int IdScdPrevHistIn = Shader.PropertyToID("_ScdPrevHistIn");
        public static readonly int IdScdPrevHistOut = Shader.PropertyToID("_ScdPrevHistOut");
        public static readonly int IdScdTemp = Shader.PropertyToID("_ScdTemp");
        public static readonly int IdScdOutput = Shader.PropertyToID("_ScdOutput");

        // Frame interpolation shader property IDs
        public static readonly int IdDisplaySize = Shader.PropertyToID("_DisplaySize");
        public static readonly int IdOpticalFlowScale = Shader.PropertyToID("_OpticalFlowScale");
        public static readonly int IdFrameIndexSinceReset = Shader.PropertyToID("_FrameIndexSinceReset");
        public static readonly int IdInterpMode = Shader.PropertyToID("_InterpMode");
        public static readonly int IdPrevColor = Shader.PropertyToID("_PrevColor");
        public static readonly int IdCurrColor = Shader.PropertyToID("_CurrColor");
        public static readonly int IdOpticalFlow = Shader.PropertyToID("_OpticalFlow");
        public static readonly int IdOfMvFieldX = Shader.PropertyToID("_OfMvFieldX");
        public static readonly int IdOfMvFieldY = Shader.PropertyToID("_OfMvFieldY");
        public static readonly int IdOfMvFieldXRead = Shader.PropertyToID("_OfMvFieldXRead");
        public static readonly int IdOfMvFieldYRead = Shader.PropertyToID("_OfMvFieldYRead");
        public static readonly int IdMidFlowOut = Shader.PropertyToID("_MidFlowOut");
        public static readonly int IdMidFlow = Shader.PropertyToID("_MidFlow");
        public static readonly int IdOutputColor = Shader.PropertyToID("_OutputColor");

        public static ComputeShader? OpticalFlow { get { EnsureLoaded(); return _opticalFlow; } }
        public static ComputeShader? Interpolate { get { EnsureLoaded(); return _interpolate; } }

        /// <summary>
        /// Cheap hardware capability check (compute shaders + required UAV formats) that does not load compute
        /// shader assets, suitable for UI gating in OptionsPanel and avoiding shader loads when Off/Classic.
        /// </summary>
        public static bool HasComputeSupport
        {
            get
            {
                if (_testSupportedOverride.HasValue) return _testSupportedOverride.Value;
                EnsureFormatsChecked();
                return SystemInfo.supportsComputeShaders
                    && _colorUavSupported
                    && LumaFormat != GraphicsFormat.None
                    && FlowFormat != GraphicsFormat.None
                    && MidFlowFormat != GraphicsFormat.None
                    && FieldUintFormat != GraphicsFormat.None;
            }
        }

        public static bool IsSupported
        {
            get
            {
                if (_testSupportedOverride.HasValue) return _testSupportedOverride.Value;
                if (!HasComputeSupport) return false;
                EnsureLoaded();
                return _opticalFlow != null
                    && _interpolate != null
                    && KComputeOpticalFlowV5 >= 0
                    && KInterpolateFrame >= 0;
            }
        }

        /// <summary>EditMode test helper: overrides compute support probe (pass null to restore device probe).</summary>
        internal static void SetSupportedForTest(bool? supported) => _testSupportedOverride = supported;

        private static GraphicsFormat PickUavFormat(GraphicsFormat a, GraphicsFormat b = GraphicsFormat.None, GraphicsFormat c = GraphicsFormat.None)
        {
            if (a != GraphicsFormat.None && SystemInfo.IsFormatSupported(a, GraphicsFormatUsage.LoadStore)) return a;
            if (b != GraphicsFormat.None && SystemInfo.IsFormatSupported(b, GraphicsFormatUsage.LoadStore)) return b;
            if (c != GraphicsFormat.None && SystemInfo.IsFormatSupported(c, GraphicsFormatUsage.LoadStore)) return c;
            return GraphicsFormat.None;
        }

        private static void EnsureFormatsChecked()
        {
            if (_formatsChecked) return;
            _formatsChecked = true;
            if (!SystemInfo.supportsComputeShaders) return;

            LumaFormat = PickUavFormat(GraphicsFormat.R8_UInt, GraphicsFormat.R16_UInt, GraphicsFormat.R32_UInt);
            FlowFormat = PickUavFormat(GraphicsFormat.R16G16_SInt, GraphicsFormat.R32G32_SInt);
            MidFlowFormat = PickUavFormat(GraphicsFormat.R16G16_SFloat, GraphicsFormat.R32G32_SFloat);
            FieldUintFormat = PickUavFormat(GraphicsFormat.R32_UInt);
            _colorUavSupported = PickUavFormat(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormat.R8G8B8A8_UNorm) != GraphicsFormat.None;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            EnsureFormatsChecked();
            if (!SystemInfo.supportsComputeShaders) return;

            _opticalFlow = Resources.Load<ComputeShader>("FfxuFsr3OpticalFlow");
            _interpolate = Resources.Load<ComputeShader>("FfxuFsr3Interpolate");

            if (_opticalFlow == null || _interpolate == null)
            {
                Debug.LogWarning("ffx: movie-fg: FSR 3 compute shaders missing from Resources");
                return;
            }

            try
            {
                KPrepareLuma = _opticalFlow.FindKernel("PrepareLuma");
                KDownsampleLuma2x = _opticalFlow.FindKernel("DownsampleLuma2x");
                KClearScdBuffers = _opticalFlow.FindKernel("ClearScdBuffers");
                KGenerateScdHistogram = _opticalFlow.FindKernel("GenerateSCDHistogram");
                KComputeScdDivergence = _opticalFlow.FindKernel("ComputeSCDDivergence");
                KComputeLumaMad = _opticalFlow.FindKernel("ComputeLumaMad");
                KComputeOpticalFlowV5 = _opticalFlow.FindKernel("ComputeOpticalFlowV5");
                KFilterOpticalFlowV5 = _opticalFlow.FindKernel("FilterOpticalFlowV5");
                KScaleOpticalFlowV5 = _opticalFlow.FindKernel("ScaleOpticalFlowV5");

                KClearVectorField = _interpolate.FindKernel("ClearVectorField");
                KComputeOfVectorField = _interpolate.FindKernel("ComputeOpticalFlowVectorField");
                KResolveOfField = _interpolate.FindKernel("ResolveOpticalFlowField");
                KInterpolateFrame = _interpolate.FindKernel("InterpolateFrame");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ffx: movie-fg: FSR 3 compute kernels unavailable ({e.Message})");
                _opticalFlow = null;
                _interpolate = null;
            }
        }
    }
}
