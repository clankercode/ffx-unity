using System;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>Which end of the mask is blurred.</summary>
    public enum MaskPolarity
    {
        /// <summary>Bright mask = sharp, dark mask = blurred.</summary>
        BrightIsSharp = 0,
        /// <summary>Bright mask = blurred, dark mask = sharp.</summary>
        BrightIsBlurred = 1,
    }

    /// <summary>
    /// The settings of one blur-from-mask (<see cref="MaskedBlur.Record"/>). Radii and offsets are in pixels of
    /// a 1080-line picture and scale with the source's height, so a look is the same at every resolution.
    /// </summary>
    [Serializable]
    public struct MaskedBlurSettings
    {
        /// <summary>
        /// The blur where the mask asks for none and for all of it: a Gaussian's standard deviation, as in CSS
        /// <c>blur()</c> (the visible spread is about twice that). Up to <see cref="MaskedBlur.MaxRadius"/> source pixels.
        /// </summary>
        public float MinRadius, MaxRadius;
        /// <summary>The mask is taken as (mask - 0.5) x contrast + 0.5 + bias, clamped to 0..1.</summary>
        public float MaskContrast, MaskBias;
        public MaskPolarity Polarity;
        /// <summary>The mask's UV is the picture's UV x scale + offset (the mask's own wrap mode applies).</summary>
        public Vector2 MaskScale, MaskOffset;
        /// <summary>Weights of the mask's channels: (1,0,0,0) reads red, (0,0,0,1) alpha.</summary>
        public Vector4 MaskChannel;
        /// <summary>
        /// The result is multiplied by tint x brightness, after the saturation (1 leaves it alone). Tint and Light
        /// are linear-light values: for a colour picked on screen, give its <c>.linear</c>.
        /// </summary>
        public Color Tint;
        public float Brightness, Saturation;
        /// <summary>Light added where the mask is bright (rgb, usually dim): the mask shows as light on the glass.</summary>
        public Color Light;
        /// <summary>
        /// How far the mask's slope bends the view: pixels per unit of mask difference across
        /// <see cref="MaskedBlur.GradientStep"/> pixels either way. 0 is off.
        /// </summary>
        public float Refraction;
        /// <summary>How much further red bends, and blue less, than green (pixels, as Refraction). 0 is off.</summary>
        public float Chromatic;
        /// <summary>Shows the blur amount (0 sharp to 1 fully blurred) as grey, for tuning a mask.</summary>
        public bool ShowAmount;
        /// <summary>
        /// While anything is blurred, the pyramid is built for at least this radius. A blur whose radius changes from
        /// frame to frame (a fade) then keeps one set of passes: each other depth is another frame layout for the
        /// renderer to work out, on the frame it first appears. 0: as deep as the radii need. <see cref="Faded"/> sets it.
        /// </summary>
        public float PyramidRadius;
        /// <summary>
        /// Lane B429: the result is opaque (alpha 1) instead of keeping the source's alpha. For a blur drawn as a
        /// texture over other things (the HUD glass): the frame's alpha is whatever the game's and the effects' last
        /// writes left there, not coverage, and a blur that kept it let the dark backing under a bar show through
        /// in the shapes of wings and effect discs.
        /// </summary>
        public bool Opaque;

        public static MaskedBlurSettings Default => new MaskedBlurSettings
        {
            MinRadius = 0f, MaxRadius = 12f, MaskContrast = 1f, MaskBias = 0f, Polarity = MaskPolarity.BrightIsSharp,
            MaskScale = Vector2.one, MaskOffset = Vector2.zero, MaskChannel = new Vector4(1, 0, 0, 0),
            Tint = Color.white, Brightness = 1f, Saturation = 1f, Light = Color.black,
            Refraction = 0f, Chromatic = 0f, ShowAmount = false,
        };

        /// <summary>
        /// The settings at a strength of 0 (the source unchanged) to 1 (these settings): the blur, the bend and
        /// the colour all ease in together, which reads as the glass sliding into focus. For fades.
        /// </summary>
        public MaskedBlurSettings Faded(float strength)
        {
            strength = Mathf.Clamp01(strength);
            var s = this;
            // (the pyramid stays as deep as the full look's, however far the fade has got)
            s.PyramidRadius = Mathf.Max(PyramidRadius, Mathf.Max(MinRadius, MaxRadius));
            s.MinRadius *= strength; s.MaxRadius *= strength;
            s.Refraction *= strength; s.Chromatic *= strength;
            s.Tint = Color.Lerp(Color.white, Tint, strength);
            s.Brightness = Mathf.Lerp(1f, Brightness, strength);
            s.Saturation = Mathf.Lerp(1f, Saturation, strength);
            s.Light = Light * strength;
            return s;
        }
    }
}
