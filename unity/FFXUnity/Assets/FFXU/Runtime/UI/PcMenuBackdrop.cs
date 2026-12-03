using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The paused frame behind the PC menu, captured and blurred once when it opens (ClassicPost enqueues
    /// <see cref="CapturePass"/> only while a capture is wanted), then shown as a still while the world camera rests.
    /// The texture and its UI background are made ahead of time (<see cref="Prepare"/>), and a hidden capture at
    /// start-up builds the blur's pipeline state, so the first open does no allocation or shader work.
    /// </summary>
    internal sealed class PcMenuBackdrop
    {
        internal static PcMenuBackdrop Current { get; private set; }
        private readonly VisualElement _image;
        private RTHandle _texture;
        private Camera _camera;
        private bool _cameraEnabled, _warming, _warned, _restCameraWas;
        private Camera _restCamera;
        private int _capturedAt = -1, _wantedAt = -1;
        internal bool WantsCapture { get; private set; }
        /// <summary>A hidden capture has run: the blur's shaders and pipeline state exist.</summary>
        internal bool Warm { get; private set; }

        internal PcMenuBackdrop(VisualElement parent)
        {
            _image = new VisualElement { pickingMode = PickingMode.Ignore };
            _image.style.position = Position.Absolute;
            _image.style.left = _image.style.right = _image.style.top = _image.style.bottom = 0;
            _image.style.unityBackgroundImageTintColor = new Color(0.48f, 0.56f, 0.57f);
            _image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            _image.usageHints = UsageHints.DynamicTransform;
            parent.Add(_image); ShowImage(false);
        }

        // On or off screen by translate, as PauseView does its layers: never display:none, so the image's render data
        // (and its texture binding) is made once, in the warm-up.
        private void ShowImage(bool show)
        {
            var at = show ? new Translate(0, 0) : new Translate(-100000, 0);
            if (_image.style.translate.value.x.value != at.x.value) _image.style.translate = at;
        }

        /// <summary>Allocates the quarter-size texture for this screen and binds it as the image's background.</summary>
        internal void Prepare(int width, int height)
        {
            int w = Mathf.Max(1, width / 4), h = Mathf.Max(1, height / 4);
            if (_texture != null && _texture.rt.width == w && _texture.rt.height == h) return;
            _texture?.Release();
            _texture = RTHandles.Alloc(w, h, colorFormat: GraphicsFormat.R8G8B8A8_UNorm,
                filterMode: FilterMode.Bilinear, name: "PC menu backdrop");
            _image.style.backgroundImage = Background.FromRenderTexture(_texture.rt);
        }

        /// <summary>One capture with nothing shown, to build the blur passes before the first open.</summary>
        internal void WarmUp()
        {
            if (Warm || Current != null && Current != this) return;
            Current = this;
            _warming = true;
            _wantedAt = Time.frameCount;
            WantsCapture = true;
        }

        /// <summary>
        /// The open menu's resting state for one frame, hidden by the caller: the still shown and the world camera off,
        /// so the first open's UI-only frame (and its pipeline) is not new. Then one GPU readback and PNG encode of the
        /// still, so the process's first readback (B14's pre-menu save thumbnail on the open edge) is not the first.
        /// </summary>
        internal void WarmResting(bool on)
        {
            ShowImage(on);
            if (on) { _restCamera = Ui.Camera; _restCameraWas = _restCamera != null && _restCamera.enabled; }
            if (_restCamera != null && _restCameraWas) _restCamera.enabled = !on;
            if (!on) _restCamera = null;
            if (!on || _texture == null || !SystemInfo.supportsAsyncGPUReadback) return;
            uint w = (uint)_texture.rt.width, h = (uint)_texture.rt.height;
            AsyncGPUReadback.Request(_texture.rt, 0, TextureFormat.RGBA32, result =>
            {
                if (result.hasError) return;
                using var png = ImageConversion.EncodeNativeArrayToPNG(result.GetData<byte>(), GraphicsFormat.R8G8B8A8_UNorm, w, h);
            });
        }

        internal void Start()
        {
            Current = this;
            _warming = false;
            _camera = Ui.Camera;
            _cameraEnabled = _camera != null && _camera.enabled;
            _capturedAt = -1;
            _wantedAt = Time.frameCount;
            WantsCapture = true;
        }

        /// <summary>Called each frame: finishes a warm-up, shows the still once captured, rests or wakes the camera.</summary>
        internal void Tick(bool open, bool live)
        {
            if (_warming)
            {
                if (_capturedAt >= 0) { _warming = false; Warm = true; WantsCapture = false; if (Current == this) Current = null; }
                else if (Time.frameCount - _wantedAt > 30) { _warming = false; Warm = true; WantsCapture = false; if (Current == this) Current = null; }
                return;
            }
            if (!open) return;
            if (_capturedAt < 0)
            {
                // The camera draws straight to the back buffer (no intermediate texture): no capture; keep the dim.
                if (WantsCapture && Time.frameCount - _wantedAt > 5 && !_warned)
                {
                    _warned = true;
                    Debug.LogWarning("ffx pc-menu: no frame to capture behind the menu; showing the plain dim");
                }
                return;
            }
            if (Time.frameCount <= _capturedAt) return;
            ShowImage(!live);
            if (_camera != null && _cameraEnabled && _camera.enabled != live) _camera.enabled = live;
        }

        /// <summary>Takes a new still (after a live page, so the backdrop shows the changed picture).</summary>
        internal void Recapture()
        {
            if (Current != this || _camera == null) return;
            if (_cameraEnabled && !_camera.enabled) _camera.enabled = true;
            ShowImage(false);
            _capturedAt = -1;
            _wantedAt = Time.frameCount;
            WantsCapture = true;
        }

        internal void Stop()
        {
            if (_warming) return;
            if (Current == this) Current = null;
            WantsCapture = false;
            ShowImage(false);
            if (_camera != null && _cameraEnabled) _camera.enabled = true;
        }

        internal void Dispose() { _warming = false; Stop(); _texture?.Release(); _texture = null; }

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
                target.Prepare(desc.width, desc.height);
                int w = target._texture.rt.width, h = target._texture.rt.height;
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
