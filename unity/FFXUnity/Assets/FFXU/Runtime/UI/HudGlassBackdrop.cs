// FFXU (lane B320, boss-bars / API 14): lazy quarter-resolution frosted-glass backdrop capture for HUD bars.
using FFXU.Runtime.Looks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Captures and blurs a quarter-resolution copy of the active battle frame for API 14 frosted-glass HUD tracks
    /// (<c>PcMenuBlur.shader</c>). Zero GPU or render-pass cost when no visible HUD bar requests glass: the URP pass
    /// attaches to <see cref="LookPasses"/> only while requested and detaches automatically once idle.
    /// </summary>
    public static class HudGlassBackdrop
    {
        private const int Downsample = 4;
        private const int IdleFramesBeforeDetach = 3;

        private static GlassPass _pass;
        private static Material _blurMaterial;
        private static RTHandle _blurred;
        private static bool _attached, _shaderMissing;
        private static int _requestedFrame = -100;
        private static int _capturedFrame = -100;

        /// <summary>The blurred live backdrop texture when captured recently, else null (caller draws translucent fallback).</summary>
        public static Texture Texture =>
            _blurred != null && _blurred.rt != null && Time.frameCount - _capturedFrame <= 2 ? _blurred.rt : null;

        /// <summary>Called once per frame by HUD views that have at least one visible frosted-glass bar.</summary>
        public static void RequestFrame()
        {
            if (_shaderMissing) return;
            _requestedFrame = Time.frameCount;
            if (!_attached)
            {
                if (_blurMaterial == null)
                {
                    var shader = Resources.Load<Shader>("PcMenuBlur");
                    if (shader == null) { _shaderMissing = true; return; }
                    _blurMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, name = "HUD Glass Blur" };
                }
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
            if (_blurMaterial != null)
            {
                if (Application.isPlaying) Object.Destroy(_blurMaterial);
                else Object.DestroyImmediate(_blurMaterial);
                _blurMaterial = null;
            }
            _pass = null;
            _shaderMissing = false;
            _requestedFrame = -100;
            _capturedFrame = -100;
        }

        private static void EnsureTarget(int sourceW, int sourceH)
        {
            int w = Mathf.Max(4, sourceW / Downsample);
            int h = Mathf.Max(4, sourceH / Downsample);
            if (_blurred != null && _blurred.rt != null && _blurred.rt.width == w && _blurred.rt.height == h) return;
            _blurred?.Release();
            _blurred = RTHandles.Alloc(w, h, colorFormat: GraphicsFormat.R8G8B8A8_UNorm,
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
                if (_blurMaterial == null || Time.frameCount - _requestedFrame > 1) return;
                var resources = data.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture;
                var desc = graph.GetTextureDesc(source);
                if (desc.width <= 0 || desc.height <= 0) return;
                EnsureTarget(desc.width, desc.height);
                if (_blurred == null || _blurred.rt == null) return;
                int w = _blurred.rt.width, h = _blurred.rt.height;
                var dst = graph.ImportTexture(_blurred);
                var half = graph.CreateTexture(new TextureDesc(w, h)
                {
                    colorFormat = GraphicsFormat.R8G8B8A8_UNorm,
                    filterMode = FilterMode.Bilinear,
                    name = "HUD glass blur H",
                });
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, half, _blurMaterial, 0), passName: "HUD glass blur H");
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(half, dst, _blurMaterial, 1), passName: "HUD glass blur V");
                _capturedFrame = Time.frameCount;
            }
        }
    }
}
