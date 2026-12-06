#nullable enable
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B87: coverage-mask and supersampling rules for the turn-order bar's avatar outlines (<see cref="BattlePortraits"/>
    /// and <c>PortraitOutline.shader</c>). Models are told from their backdrop by the alpha coverage written by their own
    /// draw (cleared to 0, opaque draws write 1, clipped/hidden fragments write nothing, 4x MSAA + supersampling resolves
    /// exact sub-pixel coverage) rather than by colour keying.
    /// </summary>
    internal static class PortraitOutlineMask
    {
        /// <summary>
        /// Minimum per-slot canvas resolution so razor-thin alpha-tested details (Lulu's hair pins) stay above mip
        /// alpha-cut and sub-pixel rasterization drop-off even in small CTB rows and at 720p.
        /// </summary>
        internal const int MinCanvasSize = 128;
        internal const int MaxCanvasSize = 256;
        internal const int TargetMsaa = 4;
        /// <summary>Boost applied to ring-tap coverage (4x matches 4x MSAA's 1/4-sample edge reach while staying smooth for sub-pixel parts).</summary>
        internal const float CoverageBoost = 4f;
        /// <summary>
        /// Interior coverage divisor: keeps <c>FFX_CHAR_GLASS</c> over opaque bodies (whose blended alpha can dip to 0.75)
        /// at full interior coverage 1.0 so no outline leaks onto lenses or shells.
        /// </summary>
        internal const float InsideDivisor = 0.7f;

        /// <summary>Preferred offscreen canvas format: linear HDR colour plus full-precision alpha coverage resolved by hardware MSAA.</summary>
        internal static GraphicsFormat CanvasFormat => GraphicsFormat.R16G16B16A16_SFloat;
        /// <summary>Preferred final single-sampled opaque atlas format read by UI Toolkit (<see cref="PortraitElement"/>).</summary>
        internal static GraphicsFormat AtlasFormat => GraphicsFormat.B10G11R11_UFloatPack32;

        private static bool DefaultFormatSupported(GraphicsFormat format, GraphicsFormatUsage usage) =>
            SystemInfo.IsFormatSupported(format, usage);

        /// <summary>
        /// Picks the highest-precision linear RGBA render-target format supported for rendering, blending, and sampling
        /// on the active GPU/backend, falling back cleanly when 16-bit float render targets are unavailable.
        /// </summary>
        internal static GraphicsFormat ResolveCanvasFormat(Func<GraphicsFormat, GraphicsFormatUsage, bool>? supported = null)
        {
            var check = supported ?? DefaultFormatSupported;
            if (SupportsCanvas(check, GraphicsFormat.R16G16B16A16_SFloat)) return GraphicsFormat.R16G16B16A16_SFloat;
            if (SupportsCanvas(check, GraphicsFormat.R16G16B16A16_UNorm)) return GraphicsFormat.R16G16B16A16_UNorm;
            return GraphicsFormat.R8G8B8A8_UNorm;
        }

        private static bool SupportsCanvas(Func<GraphicsFormat, GraphicsFormatUsage, bool> check, GraphicsFormat format) =>
            check(format, GraphicsFormatUsage.Render)
            && check(format, GraphicsFormatUsage.Blend)
            && check(format, GraphicsFormatUsage.Sample);

        /// <summary>Picks a supported linear render-target format for the single-sampled portrait atlas.</summary>
        internal static GraphicsFormat ResolveAtlasFormat(Func<GraphicsFormat, GraphicsFormatUsage, bool>? supported = null)
        {
            var check = supported ?? DefaultFormatSupported;
            if (check(GraphicsFormat.B10G11R11_UFloatPack32, GraphicsFormatUsage.Render)
                && check(GraphicsFormat.B10G11R11_UFloatPack32, GraphicsFormatUsage.Sample))
                return GraphicsFormat.B10G11R11_UFloatPack32;
            if (check(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.Render)
                && check(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.Sample))
                return GraphicsFormat.R16G16B16A16_SFloat;
            return GraphicsFormat.R8G8B8A8_UNorm;
        }

        /// <summary>Picks a supported depth format for the offscreen portrait canvas.</summary>
        internal static GraphicsFormat ResolveDepthFormat(Func<GraphicsFormat, GraphicsFormatUsage, bool>? supported = null)
        {
            var check = supported ?? DefaultFormatSupported;
            if (check(GraphicsFormat.D24_UNorm_S8_UInt, GraphicsFormatUsage.Render)) return GraphicsFormat.D24_UNorm_S8_UInt;
            if (check(GraphicsFormat.D32_SFloat_S8_UInt, GraphicsFormatUsage.Render)) return GraphicsFormat.D32_SFloat_S8_UInt;
            if (check(GraphicsFormat.D24_UNorm, GraphicsFormatUsage.Render)) return GraphicsFormat.D24_UNorm;
            return GraphicsFormat.D16_UNorm;
        }

        /// <summary>Steps down MSAA cleanly to the highest power-of-two sample count supported on the canvas format (1..target).</summary>
        internal static int ResolveMsaa(int supportedSamples, int targetMsaa = TargetMsaa)
        {
            int target = Mathf.Max(1, targetMsaa);
            if (supportedSamples >= 8 && target >= 8) return 8;
            if (supportedSamples >= 4 && target >= 4) return 4;
            if (supportedSamples >= 2 && target >= 2) return 2;
            return 1;
        }

        /// <summary>Per-slot stride inside the offscreen canvas (at least 2x the large slot and <see cref="MinCanvasSize"/>).</summary>
        internal static int CanvasSlotSize(int bigSlotPixels) =>
            Mathf.Clamp(Mathf.Max(bigSlotPixels * 2, MinCanvasSize), 32, MaxCanvasSize);

        /// <summary>
        /// Render resolution inside a slot's canvas cell. Party/aeon avatars always render at <paramref name="canvasSlotSize"/>
        /// so small CTB rows keep thin features steady; fiends render at 2x their output size (capped to the cell).
        /// Never exceeds <paramref name="canvasSlotSize"/> even when the output slot exceeds <see cref="MaxCanvasSize"/>.
        /// </summary>
        internal static int RenderSize(int outputSlotPixels, int canvasSlotSize, bool monster)
        {
            int maxSlot = Mathf.Max(1, canvasSlotSize);
            int want = monster ? outputSlotPixels * 2 : maxSlot;
            return Mathf.Clamp(want, 1, maxSlot);
        }

        /// <summary>
        /// Half-offset (in slot UV units) for the 4-tap bilinear box downsample: 0 when <paramref name="renderSize"/>
        /// is at most 2x <paramref name="outputSize"/> (exact 1-tap bilinear), and area-matched to stay strictly inside
        /// the output pixel footprint for 2x..4x (<c>0.5 / out - 1 / render</c>, capped at <c>0.25 / out</c> above 4x)
        /// so intermediate ratios like 2.03x (1080p 80% UI scale) or 2.46x (720p) do not blur into neighbouring pixels.
        /// </summary>
        internal static float BoxTapOffset(int renderSize, int outputSize)
        {
            if (outputSize <= 0 || renderSize <= outputSize * 2) return 0f;
            float exact = 0.5f / outputSize - 1f / renderSize;
            float maxHalf = 0.25f / outputSize;
            return Mathf.Clamp(exact, 0f, maxHalf);
        }

        /// <summary>True when the canvas-to-output ratio exceeds 2x and uses the 4-tap bilinear box downsample.</summary>
        internal static bool UsesFourTapDownsample(int renderSize, int outputSize) => BoxTapOffset(renderSize, outputSize) > 0f;

        /// <summary>
        /// Slot UV clamp pad keeping bilinear taps strictly inside the cleared canvas cell so floating-point rounding
        /// cannot sample the uncleared gutter between slots.
        /// </summary>
        internal static float ClampPad(int renderSize) => renderSize > 0 ? Mathf.Min(0.5f, 0.501f / renderSize) : 0.5f;

        /// <summary>Slot clear colour for the offscreen canvas: backdrop RGB with alpha forced to 0 (uncovered).</summary>
        internal static Color BackdropClearColor(Color backdrop) => new Color(backdrop.r, backdrop.g, backdrop.b, 0f);

        /// <summary>How much a neighbour sample with raw draw <paramref name="coverage"/> (0..1) contributes to the outline ring.</summary>
        internal static float RingContribution(float coverage) => Mathf.Clamp01(coverage * CoverageBoost);

        /// <summary>Interior opacity (0..1) of the centre pixel with raw draw <paramref name="coverage"/>.</summary>
        internal static float InteriorCoverage(float coverage) => Mathf.Clamp01(coverage / InsideDivisor);

        /// <summary>
        /// Composites the outline behind an anti-aliased model pixel (mirrors <c>PortraitOutline.shader</c>).
        /// Depends solely on draw coverage and ring hits — never on whether <paramref name="srcRgb"/> differs from
        /// <paramref name="backdrop"/>.
        /// </summary>
        internal static Color Composite(Color srcRgb, float centerCoverage, float ringHits, Color backdrop, Color outlineLinear)
        {
            if (outlineLinear.a <= 0f) return new Color(srcRgb.r, srcRgb.g, srcRgb.b, 1f);
            float inside = InteriorCoverage(centerCoverage);
            if (inside >= 0.999f) return new Color(srcRgb.r, srcRgb.g, srcRgb.b, 1f);
            float cover = Mathf.Clamp01(ringHits / 4f);
            float outAlpha = outlineLinear.a * cover;
            if (outAlpha <= 0f) return new Color(srcRgb.r, srcRgb.g, srcRgb.b, 1f);
            float backShare = 1f - inside;
            return new Color(
                Mathf.Max(0f, srcRgb.r + backShare * outAlpha * (outlineLinear.r - backdrop.r)),
                Mathf.Max(0f, srcRgb.g + backShare * outAlpha * (outlineLinear.g - backdrop.g)),
                Mathf.Max(0f, srcRgb.b + backShare * outAlpha * (outlineLinear.b - backdrop.b)),
                1f);
        }
    }
}
