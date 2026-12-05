using FFXU.Runtime.Looks;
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
    /// <para>
    /// Lane R3: that still is the "Blur" background. "Glass" (the default) opens exactly as Blur does (the capture,
    /// then the still with the camera resting), so the frame the menu opens on does the same work whatever the
    /// background. From the frame after, the world camera draws the held frame again with the caustic glass's pass
    /// (<see cref="LookPasses"/>) under the still, and the still fades away over <see cref="FadeSeconds"/>, on
    /// unscaled time. Closing eases the glass out over the same time. "Dim" shows the picture under the plain dim.
    /// A device that cannot run the glass gets Blur.
    /// </para>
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

        // ---- lane R3: the glass ----
        internal const float FadeSeconds = 0.2f;
        /// <summary>The share of the plain dim kept over the glass (it also sets the HUD back a little).</summary>
        private const float GlassDim = 0.2f, PlainDim = 0.68f;
        private static readonly Color DimColour = new Color(6 / 255f, 21 / 255f, 28 / 255f);
        // The glass is darkened and cooled as the still is (its UI tint), in the pass, so that eases in with the blur.
        // The pass works in linear light: the display factors, converted.
        private static readonly Color GlassTint = new Color(0.62f, 0.70f, 0.71f).linear;
        private static MenuBackgroundSettings _settings;
        /// <summary>
        /// The menu background's settings as this run uses them: the saved ones, or (with one of the --menu-* arguments)
        /// a copy with the command line's values, which the menu's rows then change for the run without saving.
        /// </summary>
        internal static MenuBackgroundSettings Settings => _settings ??=
            GameSettings.Arg("menu-background") != null || GameSettings.Arg("menu-glass") != null || GameSettings.Arg("menu-glass-polarity") != null
                ? UserSettings.Current.MenuBackground.WithOverrides(GameSettings.Arg) : UserSettings.Current.MenuBackground;
        /// <summary>The background a device shows for the one asked for: Blur where it cannot run the glass.</summary>
        internal static MenuBackground Resolve(MenuBackground wanted, bool glassSupported) =>
            wanted == MenuBackground.Glass && !glassSupported ? MenuBackground.Blur : wanted;
        /// <summary>The fade one frame on: all the way in <see cref="FadeSeconds"/>, whatever the frame rate.</summary>
        internal static float Step(float fade, float target, float seconds) => Mathf.MoveTowards(fade, target, seconds / FadeSeconds);
        internal static float Ease(float t) => t * t * (3 - 2 * t);
        /// <summary>
        /// Where the glass is heading: fully on only behind a menu that was really opened (<see cref="Start"/>; the
        /// warm-up's dry run of the open code is not one), in Glass mode, and not on a live page, where the picture
        /// itself is what is being set.
        /// </summary>
        internal static float FadeTarget(MenuBackground mode, bool started, bool live) =>
            started && mode == MenuBackground.Glass && !live ? 1 : 0;

        private readonly VisualElement _parent;
        private readonly UnityEngine.Events.UnityAction _beforeRender;
        private CausticGlass _glass;
        private MenuBackground _mode = MenuBackground.Blur;
        private float _fade, _fadeTarget, _dimAlpha = -1;
        private int _glassWarm, _fadeFrame = -1, _stillAt = -1;
        private bool _glassOn, _live, _crossfade;
        private float _stillOpacity = 1;
        internal MenuBackground Mode => _mode;
        /// <summary>0 (no glass) to 1 (the glass in full), before easing.</summary>
        internal float GlassFade => _fade;
        internal float GlassTarget => _fadeTarget;

        // Each frame, before anything is drawn (also after the menu has closed, while the glass eases out).
        private void BeforeRender()
        {
            if (_fadeFrame == Time.frameCount) return;
            _fadeFrame = Time.frameCount;
            bool warm = _glassWarm > 0;
            if (warm && _fade <= 0 && _fadeTarget <= 0)
            {
                // The warm-up's glass frames come after its capture, on frames the world camera draws: the frame's
                // passes are then the ones an open menu has (the glass and no capture), so the renderer has laid
                // that frame out before the first open.
                var camera = Ui.Camera;
                if (WantsCapture || camera == null || !camera.enabled) { GlassOff(); return; }
            }
            if (!warm && _fade <= 0 && _fadeTarget <= 0) { GlassOff(); return; }
            if (!CausticGlass.Supported) { _fade = _fadeTarget = 0; _glassWarm = 0; GlassOff(); return; }
            _fade = Step(_fade, _fadeTarget, Time.unscaledDeltaTime);
            _glass ??= new CausticGlass();
            var look = Settings.Glass;
            look.Blur.Tint *= GlassTint;
            look.Blur.Light *= GlassTint.g;
            _glass.Look = look;
            // (the warm-up: a strength too small to see, so the first open makes no shader, texture or code)
            // (under the opening's still the glass is already whole: what fades is the still)
            _glass.Strength = warm && _fade <= 0 ? 0.001f : _crossfade ? 1f : Ease(_fade);
            _glass.Update(Screen.width, Screen.height);
            if (!_glassOn) { LookPasses.Add(_glass.Pass); _glassOn = true; }
            if (warm) _glassWarm--;
            if (Current != this || _warming || _mode != MenuBackground.Glass) return;
            SetDim(_crossfade ? GlassDim : Mathf.Lerp(PlainDim, GlassDim, Ease(_fade)));
            if (!_crossfade) return;
            SetStill(1 - Ease(_fade));
            if (_fade >= 1) EndCrossfade();
        }

        private void SetStill(float opacity)
        {
            if (opacity == _stillOpacity) return;
            _stillOpacity = opacity;
            _image.style.opacity = opacity;
        }

        private void EndCrossfade()
        {
            if (_crossfade) ShowImage(false);
            _crossfade = false;
            SetStill(1);
        }

        private void GlassOff()
        {
            if (!_glassOn) return;
            _glassOn = false;
            LookPasses.Remove(_glass.Pass);
        }

        // The dim behind the menu is the parent's own background (its style sheet's); under the glass it is lighter.
        private void SetDim(float alpha)
        {
            if (alpha == _dimAlpha) return;
            _dimAlpha = alpha;
            if (alpha < 0) _parent.style.backgroundColor = StyleKeyword.Null;
            else _parent.style.backgroundColor = new Color(DimColour.r, DimColour.g, DimColour.b, alpha);
        }

        private void SetMode(MenuBackground mode)
        {
            _mode = mode;
            EndCrossfade();
            if (mode != MenuBackground.Glass) SetDim(-1);
            if (mode == MenuBackground.Blur) { _fade = _fadeTarget = 0; Recapture(); return; }
            // Glass and Dim: no still; the camera keeps drawing the held frame.
            WantsCapture = false;
            _capturedAt = -1;
            ShowImage(false);
            if (_camera != null && _cameraEnabled && !_camera.enabled) _camera.enabled = true;
        }

        internal PcMenuBackdrop(VisualElement parent)
        {
            _parent = parent;
            _beforeRender = BeforeRender;
            Application.onBeforeRender += _beforeRender;
            _image = new VisualElement { pickingMode = PickingMode.Ignore };
            _image.style.position = Position.Absolute;
            _image.style.left = _image.style.right = _image.style.top = _image.style.bottom = 0;
            _image.style.unityBackgroundImageTintColor = new Color(0.48f, 0.56f, 0.57f);
            _image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            _image.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor; // (its opacity fades under the glass)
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
            _glassWarm = 3;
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
            // Only a backdrop rests the world camera, so a camera that is off here is one the backdrop under this
            // menu (the field menu's, when the Esc menu opens over it) is handing back: this menu captures the world.
            _cameraEnabled = _camera != null;
            _capturedAt = -1;
            _wantedAt = Time.frameCount;
            _mode = Resolve(Settings.Mode, CausticGlass.Supported);
            // Glass opens on the still too: the open frame and the next are Blur's, whatever the background.
            WantsCapture = _mode != MenuBackground.Dim;
            if (WantsCapture && _camera != null && !_camera.enabled) _camera.enabled = true;
            _live = false;
            _stillAt = -1;
            EndCrossfade();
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
            // (the warm-up's dry run comes here without Start: it walks the still's path below, as it always did)
            bool started = Current == this;
            if (started)
            {
                var mode = Resolve(Settings.Mode, CausticGlass.Supported);
                if (mode != _mode) SetMode(mode);
                _live = live;
            }
            bool glass = started && _mode == MenuBackground.Glass;
            if (!glass) _fadeTarget = 0;
            if (started && _mode == MenuBackground.Dim) return;
            if (_capturedAt < 0)
            {
                // The camera draws straight to the back buffer (no intermediate texture): no capture; keep the dim.
                if (WantsCapture && Time.frameCount - _wantedAt > 5 && !_warned)
                {
                    _warned = true;
                    Debug.LogWarning("ffx pc-menu: no frame to capture behind the menu; showing the plain dim");
                }
                // No still to open on (the background was changed with the menu open): the glass eases in by itself.
                if (glass && !WantsCapture) _fadeTarget = FadeTarget(_mode, true, live);
                return;
            }
            if (Time.frameCount <= _capturedAt) return;
            if (glass)
            {
                // The frame after the capture is Blur's: the still, the camera resting.
                if (_stillAt < 0)
                {
                    // (a glass still easing out from a menu closed a moment ago starts again from the still)
                    _stillAt = Time.frameCount; _crossfade = true; _fade = 0;
                    ShowImage(true);
                    if (_camera != null && _cameraEnabled) _camera.enabled = false;
                    return;
                }
                if (_camera != null && _cameraEnabled && !_camera.enabled) _camera.enabled = true;
                if (live) EndCrossfade();
                _fadeTarget = FadeTarget(_mode, true, live);
                return;
            }
            ShowImage(!live);
            if (_camera != null && _cameraEnabled && _camera.enabled != live) _camera.enabled = live;
        }

        /// <summary>Takes a new still (after a live page, so the backdrop shows the changed picture).</summary>
        internal void Recapture()
        {
            if (Current != this || _camera == null || _mode != MenuBackground.Blur) return;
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
            _fadeTarget = 0; _live = false;
            EndCrossfade();
            SetDim(-1);
        }

        /// <summary>
        /// Stops at once: the glass comes off this frame instead of easing out. For a backdrop that hands the screen
        /// to another menu's backdrop (the Esc menu over the field menu), where two glasses must never be on at once.
        /// </summary>
        internal void StopImmediate()
        {
            _fade = _fadeTarget = 0;
            Stop();
            GlassOff();
        }

        internal void Dispose()
        {
            _warming = false; Stop(); _texture?.Release(); _texture = null;
            Application.onBeforeRender -= _beforeRender;
            _fade = 0; GlassOff();
            _glass?.Dispose(); _glass = null;
        }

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
