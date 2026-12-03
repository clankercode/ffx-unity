using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class PcMenuBackdrop
    {
        internal static PcMenuBackdrop Current { get; private set; }
        private readonly VisualElement _image;
        private RTHandle _texture;
        private Camera _camera;
        private bool _cameraEnabled;
        private int _capturedAt = -1;
        internal bool WantsCapture { get; private set; }
        internal bool Ready => _capturedAt >= 0;

        internal PcMenuBackdrop(VisualElement parent)
        {
            _image = new VisualElement { pickingMode = PickingMode.Ignore };
            _image.style.position = Position.Absolute;
            _image.style.left = _image.style.right = _image.style.top = _image.style.bottom = 0;
            _image.style.unityBackgroundImageTintColor = new Color(0.48f, 0.56f, 0.57f);
            _image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            parent.Add(_image); Ui.Show(_image, false);
        }

        internal void Start()
        {
            Current = this;
            _camera = Ui.Camera;
            _cameraEnabled = _camera != null && _camera.enabled;
            _capturedAt = -1;
            WantsCapture = true;
        }

        internal void Tick(bool live)
        {
            if (_capturedAt < 0 || Time.frameCount <= _capturedAt) return;
            Ui.Show(_image, !live);
            if (_camera != null && _cameraEnabled && _camera.enabled != live) _camera.enabled = live;
        }

        internal void Stop()
        {
            if (Current == this) Current = null;
            WantsCapture = false;
            Ui.Show(_image, false);
            if (_camera != null && _cameraEnabled) _camera.enabled = true;
        }

        internal void Dispose() { Stop(); _texture?.Release(); _texture = null; }

        internal sealed class CapturePass : ScriptableRenderPass
        {
            private readonly Material _blur;
            internal CapturePass(Material blur)
            {
                _blur = blur;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var target = Current;
                if (target == null || !target.WantsCapture) return;
                var resources = data.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture;
                var desc = graph.GetTextureDesc(source);
                int w = Mathf.Max(1, desc.width / 4), h = Mathf.Max(1, desc.height / 4);
                if (target._texture == null || target._texture.rt.width != w || target._texture.rt.height != h)
                {
                    target._texture?.Release();
                    target._texture = RTHandles.Alloc(w, h, colorFormat: GraphicsFormat.R8G8B8A8_UNorm,
                        filterMode: FilterMode.Bilinear, name: "PC menu backdrop");
                    target._image.style.backgroundImage = Background.FromRenderTexture(target._texture.rt);
                }
                var copy = graph.ImportTexture(target._texture);
                var half = graph.CreateTexture(new TextureDesc(w, h) { colorFormat = GraphicsFormat.R8G8B8A8_UNorm, filterMode = FilterMode.Bilinear, name = "PC blur horizontal" });
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, half, _blur, 0), passName: "PC blur horizontal");
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(half, copy, _blur, 1), passName: "PC blur vertical");
                target.WantsCapture = false;
                target._capturedAt = Time.frameCount;
            }
        }
    }
}
