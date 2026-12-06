#nullable enable
using System;
using FFXU.Runtime.Looks;
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// Lane B96: blurs the scene behind the room map the same way the Esc menu does (<see cref="UI.PcMenuBackdrop"/>:
    /// <see cref="CausticGlass"/> in Glass mode, <see cref="MaskedBlurPass"/> in Blur mode, plain dim in Dim mode).
    /// Driven by the room map's opening animation (<c>shown * Eased</c>): grows in smoothly while opening, matches
    /// the Esc menu's pass and strength when open, and removes its pass from <see cref="LookPasses"/> whenever closed,
    /// showing only the minimap circle, or superseded by a menu backdrop.
    /// </summary>
    internal sealed class MapBackdrop : IDisposable
    {
        internal const float FallbackDim = 0.7f;
        // Same display-space cooling tint as PcMenuBackdrop (converted to linear light for the blur pass).
        private static readonly Color GlassTint = new Color(0.62f, 0.70f, 0.71f).linear;

        private readonly UnityEngine.Events.UnityAction _beforeRender;
        private readonly Action _onMenuStarted;
        private CausticGlass? _glass;
        private MaskedBlurPass? _blur;
        private float _strength;
        private int _frame = -1, _preparedGlassW, _preparedGlassH;
        private bool _glassOn, _blurOn, _disposed;

        /// <summary>True when a blur pass is currently registered in <see cref="LookPasses"/>.</summary>
        internal bool Active => _glassOn || _blurOn;
        internal float Strength => _strength;

        public MapBackdrop()
        {
            _beforeRender = BeforeRender;
            _onMenuStarted = Off;
            Application.onBeforeRender += _beforeRender;
            UI.PcMenuBackdrop.Started += _onMenuStarted;
        }

        /// <summary>Resolves the effective backdrop mode for the current device capabilities.</summary>
        public static MenuBackground EffectiveMode(MenuBackground wanted, bool glassSupported, bool blurSupported) => wanted switch
        {
            MenuBackground.Glass => glassSupported ? MenuBackground.Glass : blurSupported ? MenuBackground.Blur : MenuBackground.Dim,
            MenuBackground.Blur => blurSupported ? MenuBackground.Blur : MenuBackground.Dim,
            _ => MenuBackground.Dim,
        };

        /// <summary>The UI dim alpha over the blurred or unblurred scene at <paramref name="strength"/> (0..1).</summary>
        public static float DimAlpha(float strength, MenuBackground activeMode)
        {
            float s = Mathf.Clamp01(strength);
            if (s <= 0f) return 0f;
            return activeMode switch
            {
                MenuBackground.Glass => s * UI.PcMenuBackdrop.GlassDim,
                MenuBackground.Blur => s * UI.PcMenuBackdrop.PlainDim,
                _ => s * FallbackDim,
            };
        }

        /// <summary>
        /// Builds the steady-open caustic glass look matching <see cref="UI.PcMenuBackdrop"/> (same cooling tint and
        /// lift under <see cref="UI.PcMenuBackdrop.GlassDim"/>). <see cref="CausticGlass.Strength"/> then fades it
        /// smoothly with the opening animation while keeping pyramid depth constant.
        /// </summary>
        public static CausticGlassLook GlassLookFor(in CausticGlassLook baseLook)
        {
            var look = baseLook;
            float lift = UI.PcMenuBackdrop.GlassLift(1f);
            look.Blur.Tint *= GlassTint * lift;
            look.Blur.Light *= GlassTint.g * lift;
            return look;
        }

        /// <summary>Plain Gaussian blur settings for Blur mode at <paramref name="strength"/> (0..1).</summary>
        public static MaskedBlurSettings PlainBlurFor(float strength) => MaskedBlurSettings.Default.Faded(strength);

        /// <summary>
        /// Updates target blur strength from the room map's state and returns the dim overlay alpha for <c>_dim</c>.
        /// Immediately removes any active pass when strength reaches zero or a menu is active.
        /// </summary>
        public float Sync(float strength, bool blockedByMenu)
        {
            if (_disposed) return 0f;
            if (blockedByMenu || UI.PcMenuBackdrop.Current != null)
            {
                Off();
                return 0f;
            }
            float s = Mathf.Clamp01(strength);
            if (s <= 0f)
            {
                Off();
                return 0f;
            }
            if (UI.PcMenuBackdrop.AnyWarming)
            {
                Off();
                return DimAlpha(s, MenuBackground.Dim);
            }
            _strength = s;
            var mode = EffectiveMode(UI.PcMenuBackdrop.Settings.Mode, CausticGlass.Supported, MaskedBlur.Supported);
            return DimAlpha(_strength, mode);
        }

        /// <summary>Immediately removes any registered pass from <see cref="LookPasses"/>.</summary>
        public void Off()
        {
            _strength = 0f;
            GlassOff();
            BlurOff();
        }

        private void BeforeRender()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            if (_disposed || _strength <= 0f || UI.PcMenuBackdrop.Current != null || UI.PcMenuBackdrop.AnyWarming)
            {
                GlassOff();
                BlurOff();
                TickPreparedGlass();
                return;
            }
            var settings = UI.PcMenuBackdrop.Settings;
            var mode = EffectiveMode(settings.Mode, CausticGlass.Supported, MaskedBlur.Supported);
            if (mode == MenuBackground.Glass)
            {
                UI.PcMenuBackdrop.CutEasingGlass();
                BlurOff();
                _glass ??= new CausticGlass();
                _glass.Pass.Source = null;
                _glass.Look = GlassLookFor(settings.Glass);
                _glass.Strength = _strength;
                _glass.Update(Screen.width, Screen.height);
                if (!_glassOn) { LookPasses.Add(_glass.Pass); _glassOn = true; }
                return;
            }
            if (mode == MenuBackground.Blur)
            {
                UI.PcMenuBackdrop.CutEasingGlass();
                GlassOff();
                _blur ??= new MaskedBlurPass();
                _blur.Mask = null;
                _blur.Source = null;
                _blur.Settings = PlainBlurFor(_strength);
                if (!_blurOn) { LookPasses.Add(_blur); _blurOn = true; }
                return;
            }
            GlassOff();
            BlurOff();
        }

        /// <summary>
        /// Lane B129: pre-allocates and resizes the room map's caustic glass mask off the open frame (after boot warm-up
        /// and on window resize), sharing the one-target-per-frame stagger with <see cref="UI.PcMenuBackdrop"/>.
        /// </summary>
        private void TickPreparedGlass()
        {
            if (_disposed || !Application.isPlaying || Application.isBatchMode || !UI.PcMenuBackdrop.AnyWarm
                || !CausticGlass.Supported || UI.PcMenuBackdrop.Current != null || UI.PcMenuBackdrop.AnyWarming)
                return;
            int sw = Screen.width, sh = Screen.height;
            if (sw <= 0 || sh <= 0 || (sw == _preparedGlassW && sh == _preparedGlassH)) return;
            if (!UI.PcMenuBackdrop.TryTakePrepareSlot()) return;
            _glass ??= new CausticGlass();
            _glass.Look = GlassLookFor(UI.PcMenuBackdrop.Settings.Glass);
            _glass.Prepare(sw, sh);
            _preparedGlassW = sw; _preparedGlassH = sh;
        }

        private void GlassOff()
        {
            if (!_glassOn) return;
            _glassOn = false;
            if (_glass != null) LookPasses.Remove(_glass.Pass);
        }

        private void BlurOff()
        {
            if (!_blurOn) return;
            _blurOn = false;
            if (_blur != null) LookPasses.Remove(_blur);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Application.onBeforeRender -= _beforeRender;
            UI.PcMenuBackdrop.Started -= _onMenuStarted;
            Off();
            _glass?.Dispose();
            _glass = null;
            _blur = null;
        }
    }
}
