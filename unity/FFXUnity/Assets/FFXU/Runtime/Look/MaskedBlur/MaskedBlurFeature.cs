using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The renderer-feature wrapper of <see cref="MaskedBlur"/>: add it to a URP renderer for a full-screen blur
    /// driven by a mask texture (a vignette, a UI shape). Code that owns its mask at run time (the caustics) uses
    /// <see cref="MaskedBlurPass"/> directly.
    /// </summary>
    public sealed class MaskedBlurFeature : ScriptableRendererFeature
    {
        public MaskedBlurSettings settings = MaskedBlurSettings.Default;
        [Tooltip("The mask; none blurs the whole picture at the maximum radius.")]
        public Texture mask;
        public RenderPassEvent when = RenderPassEvent.AfterRenderingPostProcessing;

        private MaskedBlurPass _pass;
        private RTHandle _mask;
        private Texture _wrapped;

        public override void Create()
        {
            _pass = new MaskedBlurPass(when);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            if (!MaskedBlur.Supported || data.cameraData.cameraType != CameraType.Game) return;
            if (_wrapped != mask)
            {
                _mask?.Release();
                _mask = mask != null ? RTHandles.Alloc(mask) : null;
                _wrapped = mask;
            }
            _pass.renderPassEvent = when;
            _pass.Settings = settings;
            _pass.Mask = _mask;
            renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            _mask?.Release();
            _mask = null; _wrapped = null;
        }
    }
}
