// FFXU (lane B320, boss-bars / API 14): lazy frosted-glass backdrop capture for HUD bars.
// Lane B402: the blur is the menu's caustic glass (R3, B30): the shared masked blur with the menu's look and caustics.
using FFXU.Runtime.Looks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Captures and blurs the active battle frame for API 14 frosted-glass HUD tracks (the boss bar, fiend plates).
    /// The blur is the menu background's caustic glass: the shared <see cref="MaskedBlur"/> pyramid with the menu's
    /// glass look (<see cref="PcMenuBackdrop.Settings"/>), its radii in screen pixels, and its moving caustics as the
    /// mask, so a bar's backing reads as the Esc menu's glass does. The result is kept in one cached target at half
    /// the screen's size (the pyramid reads the full frame, so the blur is the menu's; only the result is smaller).
    /// Zero GPU or render-pass cost when no visible HUD bar requests glass: the URP pass attaches to
    /// <see cref="LookPasses"/> only while requested and detaches once idle.
    /// </summary>
    public static class HudGlassBackdrop
    {
        private const int Downsample = 2;
        private const int IdleFramesBeforeDetach = 3;

        private static GlassPass _pass;
        private static CausticGlass _glass;
        private static RTHandle _blurred;
        private static bool _attached, _unsupported;
        private static int _requestedFrame = -100;
        private static int _capturedFrame = -100;
        private static MaskedBlurSettings _settings = MaskedBlurSettings.Default;

        /// <summary>The blurred live backdrop texture when captured recently, else null (caller draws translucent fallback).</summary>
        public static Texture Texture =>
            _blurred != null && _blurred.rt != null && Time.frameCount - _capturedFrame <= 2 ? _blurred.rt : null;

        /// <summary>
        /// The bar glass's blur for these menu settings: the menu glass look's own (radii, polarity, light, bend),
        /// opaque. Lane B429: the bar's glass mesh multiplies by the texel's alpha, and the frame's alpha is whatever
        /// the game's and the effects' last writes left there (not coverage). A blur that kept it went see-through in
        /// the shapes of wings, effect discs and snow, and the dark backing under the bar showed through.
        /// </summary>
        internal static MaskedBlurSettings BlurFor(MenuBackgroundSettings menu)
        {
            var blur = menu.Glass.Blur;
            blur.Opaque = true;
            return blur;
        }

        /// <summary>The cached result's size for a frame of this size: half of it, never below 4 pixels.</summary>
        internal static Vector2Int TargetSize(int width, int height) =>
            new Vector2Int(Mathf.Max(4, width / Downsample), Mathf.Max(4, height / Downsample));

        /// <summary>Called once per frame by HUD views that have at least one visible frosted-glass bar.</summary>
        public static void RequestFrame()
        {
            if (_unsupported) return;
            if (!MaskedBlur.Supported) { _unsupported = true; return; }
            _requestedFrame = Time.frameCount;
            var look = PcMenuBackdrop.Settings.Glass;
            _settings = BlurFor(PcMenuBackdrop.Settings);
            if (CausticGlass.Supported)
            {
                // the menu's caustics at the menu's pace (the field's own clock; the texture redraws only once the
                // pattern has moved a pixel)
                _glass ??= new CausticGlass();
                _glass.Look = look;
                _glass.Strength = 1f;
                _glass.Update(Screen.width, Screen.height);
            }
            if (!_attached)
            {
                _pass ??= new GlassPass();
                LookPasses.Add(_pass);
                _attached = true;
            }
        }

        /// <summary>Called once per frame by the HUD host to detach the pass when no glass bar is active.</summary>
        public static void EndFrameCheck()
        {
            if (!_attached) return;
            if (Time.frameCount - _requestedFrame > IdleFramesBeforeDetach)
            {
                LookPasses.Remove(_pass);
                _attached = false;
            }
        }

        /// <summary>Releases GPU resources (editor teardown or runtime dispose).</summary>
        public static void Dispose()
        {
            if (_attached && _pass != null) { LookPasses.Remove(_pass); _attached = false; }
            _blurred?.Release();
            _blurred = null;
            _glass?.Dispose();
            _glass = null;
            _pass = null;
            _unsupported = false;
            _requestedFrame = -100;
            _capturedFrame = -100;
        }

        private static void EnsureTarget(int sourceW, int sourceH)
        {
            var size = TargetSize(sourceW, sourceH);
            if (_blurred != null && _blurred.rt != null && _blurred.rt.width == size.x && _blurred.rt.height == size.y) return;
            _blurred?.Release();
            // (sRGB storage: the linear frame keeps its dark shades in 8 bits; sampling gives the same linear values back)
            var format = SystemInfo.IsFormatSupported(GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormatUsage.Render)
                ? GraphicsFormat.R8G8B8A8_SRGB : GraphicsFormat.R8G8B8A8_UNorm;
            _blurred = RTHandles.Alloc(size.x, size.y, colorFormat: format,
                filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "HUD glass backdrop");
        }

        private sealed class GlassPass : ScriptableRenderPass
        {
            internal GlassPass()
            {
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                if (!MaskedBlur.Supported || Time.frameCount - _requestedFrame > 1) return;
                var resources = data.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture;
                var desc = graph.GetTextureDesc(source);
                if (desc.width <= 0 || desc.height <= 0) return;
                EnsureTarget(desc.width, desc.height);
                if (_blurred == null || _blurred.rt == null) return;
                var maskRt = _glass?.Texture?.Texture;
                var mask = maskRt != null && maskRt.rt != null ? graph.ImportTexture(maskRt) : TextureHandle.nullHandle;
                MaskedBlur.Record(graph, source, mask, _settings, graph.ImportTexture(_blurred));
                _capturedFrame = Time.frameCount;
            }
        }
    }
}
