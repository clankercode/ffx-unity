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
        /// <summary>
        /// Every backdrop (the Esc menu's, the field menu's in lane B30, and the battle results' in lane B50): the one
        /// that starts cuts the others' glass, which may still be easing out from a menu that closed a moment ago.
        /// </summary>
        private static readonly System.Collections.Generic.List<PcMenuBackdrop> All = new();
        /// <summary>Lane B96: fired synchronously when any menu backdrop starts so non-menu blurs release at once.</summary>
        internal static event System.Action Started;

        /// <summary>Lane B96: true while any menu backdrop is warming up its blur/glass passes.</summary>
        internal static bool AnyWarming
        {
            get
            {
                for (int i = 0; i < All.Count; i++)
                    if (All[i]._warming || All[i]._glassWarm > 0) return true;
                return false;
            }
        }

        /// <summary>Lane B129: true once at least one backdrop (the Esc menu's) has completed its boot warm-up.</summary>
        internal static bool AnyWarm
        {
            get
            {
                for (int i = 0; i < All.Count; i++)
                    if (All[i].Warm) return true;
                return false;
            }
        }

        private static int _lastPrepareFrame = -1;
        /// <summary>
        /// Lane B129: spreads off-open RT allocations/resizes across frames so at most one target across all backdrops
        /// is created or resized per frame (never colliding on the same frame after a window resize).
        /// </summary>
        internal static bool TryTakePrepareSlot() => TryTakePrepareSlot(Time.frameCount, ref _lastPrepareFrame);
        internal static bool TryTakePrepareSlot(int nowFrame, ref int lastFrame)
        {
            if (lastFrame == nowFrame) return false;
            lastFrame = nowFrame;
            return true;
        }

        /// <summary>
        /// Lane B96: cuts any non-active menu backdrop's glass that is still easing out, so the room map's backdrop
        /// never stacks a second full-screen blur in <see cref="LookPasses"/>.
        /// </summary>
        internal static void CutEasingGlass()
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i] != Current) All[i].CutGlass();
        }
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
        /// <summary>
        /// The dim over the game while the menu is open: the plain one (<c>.ui-dimmer</c>, Blur and Dim) and the one over
        /// the glass. Lane B29: the dim covers the game's own windows too, so it carries the darkening the world gets;
        /// the glass's tint and the still's are lifted to match (<see cref="GlassLift"/>, <see cref="StillTint"/>), so the
        /// world looks as it did and a window in the gap above the menu's box dims with it.
        /// </summary>
        internal const float GlassDim = 0.6f, PlainDim = 0.68f;
        /// <summary>The dim the glass was drawn under before lane B29 (it set only the HUD back a little).</summary>
        private const float GlassWorldDim = 0.2f;
        /// <summary>The still's tint before lane B29, when nothing was drawn over it.</summary>
        private static readonly Color StillShade = new Color(0.48f, 0.56f, 0.57f);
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
        /// <summary>The dim over the glass at an eased fade: the plain dim, then <see cref="GlassDim"/>.</summary>
        internal static float GlassOverlay(float eased) => Mathf.Lerp(PlainDim, GlassDim, eased);
        /// <summary>
        /// What the glass's tint and light are multiplied by under <see cref="GlassOverlay"/>, so the world comes out
        /// as bright as it did under the old, lighter dim (the share of the picture each dim lets through, in ratio).
        /// </summary>
        internal static float GlassLift(float eased) => (1 - Mathf.Lerp(PlainDim, GlassWorldDim, eased)) / (1 - GlassOverlay(eased));
        /// <summary>
        /// The still's tint under a dim of <paramref name="overlay"/>: as dark as it was with nothing over it, the dim
        /// doing the rest (the UI blends in linear light, so the sum is made there).
        /// </summary>
        internal static Color StillTint(float overlay)
        {
            var linear = StillShade.linear;
            float k = 1 / Mathf.Max(0.05f, 1 - overlay);
            return new Color(Mathf.Min(1, linear.r * k), Mathf.Min(1, linear.g * k), Mathf.Min(1, linear.b * k)).gamma;
        }

        private readonly VisualElement _parent;
        private readonly UnityEngine.Events.UnityAction _beforeRender;
        private CausticGlass _glass;
        private RTHandle _source;
        private MenuBackground _mode = MenuBackground.Blur;
        private float _fade, _fadeTarget, _dimAlpha = -1;
        private int _glassWarm, _fadeFrame = -1, _stillAt = -1;
        private int _preparedTexW, _preparedTexH, _preparedGlassW, _preparedGlassH;
        private bool _glassOn, _live, _crossfade, _sourceDimImage;
        private float _stillOpacity = 1, _stillTintFor = -1;
        internal MenuBackground Mode => _mode;
        /// <summary>The still (tests: where it sits among the UI root's children).</summary>
        internal VisualElement Still => _image;
        /// <summary>0 (no glass) to 1 (the glass in full), before easing.</summary>
        internal float GlassFade => _fade;
        internal float GlassTarget => _fadeTarget;
        /// <summary>Lane B504, for the results clip log: the dim layer's current alpha (-1 until it is first set).</summary>
        internal float DimAlpha => _dimAlpha;
        /// <summary>True when using a pre-captured source frame (lane B50: battle results).</summary>
        internal bool HasSource => _source != null && _source.rt != null;
        /// <summary>For cost measurements (lane B50): the caustic glass's blur pass (null until created).</summary>
        internal MaskedBlurPass GlassPass => _glass?.Pass;
        /// <summary>True when a requested blur capture timed out without a render target to read.</summary>
        private bool CaptureTimedOut => WantsCapture && _capturedAt < 0 && Time.frameCount - _wantedAt > 5;
        /// <summary>Whether this backdrop has a visual (glass, still or dimmed picture) ready to show behind its screen.</summary>
        internal bool HasVisual
        {
            get
            {
                if (Current != this) return false;
                if (_mode == MenuBackground.Glass) return CausticGlass.Supported && (HasSource || _capturedAt >= 0 || !WantsCapture);
                if (_mode == MenuBackground.Blur) return (_capturedAt >= 0 && _texture != null && _texture.rt != null) || (WantsCapture && !CaptureTimedOut);
                return HasSource || _camera != null;
            }
        }

        // Each frame, before anything is drawn (also after the menu has closed, while the glass or source fades out).
        private void BeforeRender()
        {
            if (_fadeFrame == Time.frameCount) return;
            _fadeFrame = Time.frameCount;
            if (HasSource) { BeforeRenderSource(); return; }
            if (_glass != null) _glass.Pass.Source = null;
            bool warm = _glassWarm > 0;
            if (warm && _fade <= 0 && _fadeTarget <= 0)
            {
                // The warm-up's glass frames come after its capture, on frames the world camera draws: the frame's
                // passes are then the ones an open menu has (the glass and no capture), so the renderer has laid
                // that frame out before the first open.
                var camera = Ui.Camera;
                if (WantsCapture || camera == null || !camera.enabled) { GlassOff(); return; }
            }
            if (!warm && _fade <= 0 && _fadeTarget <= 0)
            {
                GlassOff();
                TickPreparedSize();
                return;
            }
            if (!CausticGlass.Supported) { _fade = _fadeTarget = 0; _glassWarm = 0; GlassOff(); return; }
            _fade = Step(_fade, _fadeTarget, Time.unscaledDeltaTime);
            _glass ??= new CausticGlass();
            var look = Settings.Glass;
            // lane B29: lifted while the open menu's dim is over it (that dim covers the game's windows as well)
            float lift = Current == this && !_warming && _mode == MenuBackground.Glass ? GlassLift(_crossfade ? 1 : Ease(_fade)) : 1;
            look.Blur.Tint *= GlassTint * lift;
            look.Blur.Light *= GlassTint.g * lift;
            _glass.Look = look;
            // (the warm-up: a strength too small to see, so the first open makes no shader, texture or code)
            // (under the opening's still the glass is already whole: what fades is the still)
            _glass.Strength = warm && _fade <= 0 ? 0.001f : _crossfade ? 1f : Ease(_fade);
            _glass.Update(Screen.width, Screen.height);
            if (!_glassOn) { LookPasses.Add(_glass.Pass); _glassOn = true; }
            if (warm) _glassWarm--;
            if (Current != this || _warming || _mode != MenuBackground.Glass) return;
            SetDim(_crossfade ? GlassDim : GlassOverlay(Ease(_fade)));
            if (!_crossfade) return;
            SetStill(1 - Ease(_fade));
            if (_fade >= 1) EndCrossfade();
        }

        // Lane B50: a pre-captured source frame (battle results, where the live camera sits behind the game's black
        // fade). All three modes (Glass, Blur, Dim) fade smoothly in from black on open and back out on close over
        // FadeSeconds (0.2 s), matching the Esc menu's steady look pixel for pixel.
        private void BeforeRenderSource()
        {
            if (_fade <= 0 && _fadeTarget <= 0)
            {
                GlassOff();
                ShowImage(false);
                SetStill(1);
                if (Current != this) { _source = null; SetDim(-1); }
                return;
            }
            if (_mode == MenuBackground.Glass)
            {
                if (!CausticGlass.Supported) { _fade = _fadeTarget = 0; GlassOff(); if (Current != this) { _source = null; SetDim(-1); } return; }
                _fade = Step(_fade, _fadeTarget, Time.unscaledDeltaTime);
                float e = Ease(_fade);
                _glass ??= new CausticGlass();
                _glass.Pass.Source = _source;
                var look = Settings.Glass;
                float lift = GlassLift(1f);
                look.Blur.Tint *= GlassTint * (lift * e);
                look.Blur.Light *= GlassTint.g * (lift * e);
                _glass.Look = look;
                _glass.Strength = 1f;
                _glass.Update(Screen.width, Screen.height);
                if (!_glassOn) { LookPasses.Add(_glass.Pass); _glassOn = true; }
                SetDim(Current == this ? GlassDim : GlassDim * e);
                if (_fade <= 0 && _fadeTarget <= 0) { GlassOff(); if (Current != this) { _source = null; SetDim(-1); } }
                return;
            }
            GlassOff();
            if (_mode == MenuBackground.Blur && _capturedAt < 0) return;
            _fade = Step(_fade, _fadeTarget, Time.unscaledDeltaTime);
            float alpha = Ease(_fade);
            if (_fade <= 0 && _fadeTarget <= 0)
            {
                ShowImage(false);
                SetStill(1);
                if (Current != this) { _source = null; SetDim(-1); }
                return;
            }
            ShowImage(true);
            SetStill(alpha);
            SetDim(Current == this ? PlainDim : PlainDim * alpha);
        }

        private void BindStillImage(bool dimSource)
        {
            if (dimSource && HasSource)
            {
                LivePicture.Show(_image, _source.rt, PutBackground);
                _sourceDimImage = true;
                _stillTintFor = -1;
                _image.style.unityBackgroundImageTintColor = Color.white;
                return;
            }
            if (_sourceDimImage)
            {
                _sourceDimImage = false;
                if (_texture != null && _texture.rt != null) LivePicture.Show(_image, _texture.rt, PutBackground);
                _stillTintFor = -1;
            }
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
        // The still is behind the game's windows and this dim over them (lane B29): its tint follows the dim.
        private void SetDim(float alpha)
        {
            float overlay = alpha < 0 ? PlainDim : alpha;
            if (!_sourceDimImage && overlay != _stillTintFor) { _stillTintFor = overlay; _image.style.unityBackgroundImageTintColor = StillTint(overlay); }
            if (alpha == _dimAlpha) return;
            _dimAlpha = alpha;
            if (alpha < 0) _parent.style.backgroundColor = StyleKeyword.Null;
            else _parent.style.backgroundColor = new Color(DimColour.r, DimColour.g, DimColour.b, alpha);
        }

        private void SetMode(MenuBackground mode)
        {
            _mode = mode;
            EndCrossfade();
            if (HasSource)
            {
                if (mode == MenuBackground.Glass)
                {
                    WantsCapture = false;
                    _capturedAt = -1;
                    ShowImage(false);
                    if (_camera != null && _cameraEnabled && !_camera.enabled) _camera.enabled = true;
                    _fadeTarget = 1;
                    return;
                }
                GlassOff();
                SetDim(-1);
                if (mode == MenuBackground.Blur)
                {
                    BindStillImage(false);
                    if (_camera != null && _cameraEnabled && !_camera.enabled) _camera.enabled = true;
                    ShowImage(false);
                    _capturedAt = -1;
                    _wantedAt = Time.frameCount;
                    WantsCapture = true;
                    _fadeTarget = 1;
                    return;
                }
                WantsCapture = false;
                _capturedAt = -1;
                BindStillImage(true);
                ShowImage(true);
                _fadeTarget = 1;
                return;
            }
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
            All.Add(this);
            _image = new VisualElement { pickingMode = PickingMode.Ignore };
            _image.style.position = Position.Absolute;
            _image.style.left = _image.style.right = _image.style.top = _image.style.bottom = 0;
            _stillTintFor = PlainDim;
            _image.style.unityBackgroundImageTintColor = StillTint(PlainDim);
            _image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            _image.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor; // (its opacity fades under the glass)
            // Lane B29: behind every UI element, the game's message windows included, not in the menu's layer: the
            // windows stay where they are, under the menu's dim, as the world does (a still in the layer hid them).
            if (parent.parent != null) parent.parent.Insert(0, _image); else parent.Add(_image);
            ShowImage(false);
        }

        // On or off screen by translate, as PauseView does its layers: never display:none, so the image's render data
        // (and its texture binding) is made once, in the warm-up.
        private void ShowImage(bool show)
        {
            var at = show ? new Translate(0, 0) : new Translate(-100000, 0);
            if (_image.style.translate.value.x.value != at.x.value) _image.style.translate = at;
        }

        /// <summary>
        /// Lane B129: keeps this backdrop's capture texture and caustic-glass mask sized for the current window/render
        /// target while the menu is closed, spread one target per frame across all backdrops (<see cref="TryTakePrepareSlot"/>),
        /// so opening any menu (Esc, Field, Battle results) after boot or a window/render-scale resize allocates nothing.
        /// </summary>
        private void TickPreparedSize()
        {
            if (!Application.isPlaying || Application.isBatchMode || Current == this || _warming || AnyWarming || !AnyWarm) return;
            int sw = Screen.width, sh = Screen.height;
            if (sw <= 0 || sh <= 0) return;
            var cam = Ui.Camera;
            int tw = cam != null && cam.scaledPixelWidth > 0 ? cam.scaledPixelWidth : sw;
            int th = cam != null && cam.scaledPixelHeight > 0 ? cam.scaledPixelHeight : sh;
            if (tw != _preparedTexW || th != _preparedTexH)
            {
                if (!TryTakePrepareSlot()) return;
                Prepare(tw, th);
                _preparedTexW = tw; _preparedTexH = th;
                return;
            }
            if (CausticGlass.Supported && (sw != _preparedGlassW || sh != _preparedGlassH))
            {
                if (!TryTakePrepareSlot()) return;
                _glass ??= new CausticGlass();
                _glass.Look = Settings.Glass;
                _glass.Prepare(sw, sh);
                _preparedGlassW = sw; _preparedGlassH = sh;
            }
        }

        /// <summary>Allocates the quarter-size texture for this screen and binds it as the image's background.</summary>
        internal void Prepare(int width, int height)
        {
            int w = Mathf.Max(1, width / 4), h = Mathf.Max(1, height / 4);
            _preparedTexW = width; _preparedTexH = height;
            if (_texture != null && _texture.rt != null && _texture.rt.width == w && _texture.rt.height == h) return;
            _texture?.Release();
            _texture = RTHandles.Alloc(w, h, colorFormat: GraphicsFormat.R8G8B8A8_UNorm,
                filterMode: FilterMode.Bilinear, name: "PC menu backdrop");
            if (!_sourceDimImage) LivePicture.Show(_image, _texture.rt, PutBackground);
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
            // (outside the menu's layer, so not hidden by its warm-up opacity: as faint as that)
            SetStill(on ? 0.01f : 1);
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

        internal void Start(RTHandle source = null)
        {
            var previous = Current;
            Current = this;
            // lane B30/B50: one glass at a time. Another backdrop's glass still easing out (the Esc menu closed back
            // onto the field menu or battle results, or one menu opened just after another closed) comes off now: else
            // the world is blurred twice for the fade, and this menu's still is captured with that glass in it.
            for (int i = 0; i < All.Count; i++)
                if (All[i] != this) All[i].CutGlass();
            Started?.Invoke();
            _warming = false;
            _source = source;
            _camera = Ui.Camera;
            // A camera a previous backdrop rested (the field menu's, when the Esc menu opens over it) is handed back
            // with the screen: this menu captures the world. Any other disabled camera stays as it was.
            _cameraEnabled = _camera != null && (_camera.enabled || previous != null && previous != this && previous.Rested(_camera));
            _capturedAt = -1;
            _wantedAt = Time.frameCount;
            _mode = Resolve(Settings.Mode, CausticGlass.Supported);
            _live = false;
            _stillAt = -1;
            EndCrossfade();
            if (HasSource)
            {
                _fade = 0;
                _fadeTarget = 1;
                if (_mode == MenuBackground.Glass)
                {
                    WantsCapture = false;
                    BindStillImage(false);
                    ShowImage(false);
                    if (_cameraEnabled && !_camera.enabled) _camera.enabled = true;
                }
                else if (_mode == MenuBackground.Blur)
                {
                    BindStillImage(false);
                    ShowImage(false);
                    WantsCapture = true;
                    if (_cameraEnabled && !_camera.enabled) _camera.enabled = true;
                }
                else
                {
                    WantsCapture = false;
                    BindStillImage(true);
                    ShowImage(true);
                    SetStill(0);
                }
            }
            else
            {
                BindStillImage(false);
                // Glass opens on the still too: the open frame and the next are Blur's, whatever the background.
                WantsCapture = _mode != MenuBackground.Dim;
                if (WantsCapture && _cameraEnabled && !_camera.enabled) _camera.enabled = true;
            }
            // (a screen added at the back since, the map's, goes in front of the still: under the dim like the rest)
            if (_image.parent is { } root && root.IndexOf(_image) != 0) _image.SendToBack(); // order: one image, only when a screen went behind it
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
            if (started && HasSource)
            {
                _fadeTarget = live ? 0 : 1;
                if (_mode == MenuBackground.Glass)
                {
                    if (_camera != null && _cameraEnabled && !_camera.enabled) _camera.enabled = true;
                    return;
                }
                if (_mode == MenuBackground.Blur)
                {
                    if (_capturedAt < 0)
                    {
                        if (WantsCapture && Time.frameCount - _wantedAt > 5 && !_warned)
                        {
                            _warned = true;
                            Debug.LogWarning("ffx pc-menu: no frame to capture behind the menu; showing the fallback");
                        }
                        return;
                    }
                    if (Time.frameCount > _capturedAt && _camera != null && _cameraEnabled && _camera.enabled) _camera.enabled = false;
                    return;
                }
                if (_camera != null && _cameraEnabled && _camera.enabled) _camera.enabled = false;
                return;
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
            if (_camera != null && _cameraEnabled) _camera.enabled = true;
            _fadeTarget = 0; _live = false;
            EndCrossfade();
            if (HasSource && _fade > 0) return;
            ShowImage(false);
            SetDim(-1);
            _source = null;
        }

        /// <summary>
        /// Stops at once: the glass comes off this frame instead of easing out. For a backdrop that hands the screen
        /// to another menu's backdrop (the Esc menu over the field menu), where two glasses must never be on at once.
        /// </summary>
        internal void StopImmediate()
        {
            Stop();
            CutGlass();
        }

        // This backdrop has the camera off: it was on when the backdrop started, and it rests it behind the still.
        private bool Rested(Camera camera) => _camera == camera && _cameraEnabled && !camera.enabled;

        // The glass off at once, whatever its fade (the warm-up's glass frames are its own and stay).
        private void CutGlass()
        {
            if (_glass != null) _glass.Pass.Source = null;
            if (HasSource && Current != this) { ShowImage(false); SetDim(-1); _source = null; }
            if (_fade <= 0 && _fadeTarget <= 0) return;
            _fade = _fadeTarget = 0;
            GlassOff();
        }

        /// <summary>Tests: a glass easing out from <paramref name="fade"/>, as after a menu closed.</summary>
        internal void EaseOutForTest(float fade) { _fade = fade; _fadeTarget = 0; }

        /// <summary>Lane B471: the backdrop's picture as the element's background, for <see cref="LivePicture"/> (null: none).</summary>
        private void PutBackground(Texture? texture) =>
            _image.style.backgroundImage = texture != null ? Background.FromRenderTexture((RenderTexture)texture) : new StyleBackground(StyleKeyword.None);

        internal void Dispose()
        {
            LivePicture.Unbind(_image);
            _warming = false; StopImmediate(); _texture?.Release(); _texture = null;
            _preparedTexW = _preparedTexH = _preparedGlassW = _preparedGlassH = 0;
            Application.onBeforeRender -= _beforeRender;
            All.Remove(this);
            _fade = 0; GlassOff();
            _glass?.Dispose(); _glass = null;
            _image.RemoveFromHierarchy();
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
                var source = target.HasSource ? graph.ImportTexture(target._source) : resources.activeColorTexture;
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
