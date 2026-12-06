using System;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>One "caustic glass" look: a caustics field and the blur it drives. Plain values; JSON-friendly.</summary>
    [Serializable]
    public struct CausticGlassLook
    {
        public CausticsSettings Caustics;
        public MaskedBlurSettings Blur;
        /// <summary>Lines of the caustics texture for a 1080-line picture (its width follows the picture's shape).</summary>
        public int MaskHeight;

        /// <summary>
        /// Frosted water glass, tasteful first: slow, soft, low contrast. Bright filaments are the clearer streaks
        /// (bright = sharp, the owner's first ask); everything else is softly blurred. The streaks keep a small
        /// blur of their own (a radius of 4): a thin strip of a sharper picture shows its fine texture as a row of dots.
        /// </summary>
        public static CausticGlassLook Default
        {
            get
            {
                var look = new CausticGlassLook { Caustics = CausticsSettings.Default, Blur = MaskedBlurSettings.Default, MaskHeight = 432 };
                look.Caustics.Scale = 1.5f;
                look.Caustics.Speed = .35f;
                look.Caustics.Sharpness = .35f;
                look.Blur.MinRadius = 4f;
                look.Blur.MaxRadius = 12f;
                // a trace of light where the caustics are bright: the pattern reads as light in water, even over
                // a part of the picture too plain for its blur to show
                look.Blur.Light = new Color(.014f, .016f, .017f, 1f);
                look.Blur.Polarity = MaskPolarity.BrightIsSharp;
                return look;
            }
        }

        /// <summary>
        /// The look with every value inside the range the parts accept (a hand-edited or damaged settings file);
        /// a value that is not a number takes the default's. The default itself comes back unchanged.
        /// </summary>
        public CausticGlassLook Clamped()
        {
            var l = this;
            var d = Default;
            l.Caustics.Scale = In(l.Caustics.Scale, .1f, 16f, d.Caustics.Scale);
            l.Caustics.Speed = In(l.Caustics.Speed, 0f, 8f, d.Caustics.Speed);
            l.Caustics.Sharpness = In(l.Caustics.Sharpness, 0f, 1f, d.Caustics.Sharpness);
            l.Caustics.Brightness = In(l.Caustics.Brightness, 0f, 8f, d.Caustics.Brightness);
            l.Caustics.Contrast = In(l.Caustics.Contrast, .1f, 8f, d.Caustics.Contrast);
            l.Caustics.Distortion = In(l.Caustics.Distortion, 0f, 4f, d.Caustics.Distortion);
            l.Caustics.Focus = In(l.Caustics.Focus, 0f, 4f, d.Caustics.Focus);
            l.Caustics.Layer1Angle = In(l.Caustics.Layer1Angle, -3600f, 3600f, d.Caustics.Layer1Angle);
            l.Caustics.Layer1Drift = In(l.Caustics.Layer1Drift, -1f, 1f, d.Caustics.Layer1Drift);
            l.Caustics.Layer2Scale = In(l.Caustics.Layer2Scale, .1f, 8f, d.Caustics.Layer2Scale);
            l.Caustics.Layer2Weight = In(l.Caustics.Layer2Weight, 0f, 4f, d.Caustics.Layer2Weight);
            l.Caustics.Layer2Angle = In(l.Caustics.Layer2Angle, -3600f, 3600f, d.Caustics.Layer2Angle);
            l.Caustics.Layer2Drift = In(l.Caustics.Layer2Drift, -1f, 1f, d.Caustics.Layer2Drift);
            l.Caustics.Aspect = In(l.Caustics.Aspect, .1f, 10f, d.Caustics.Aspect);
            l.Blur.MinRadius = In(l.Blur.MinRadius, 0f, MaskedBlur.MaxRadius, d.Blur.MinRadius);
            l.Blur.MaxRadius = In(l.Blur.MaxRadius, 0f, MaskedBlur.MaxRadius, d.Blur.MaxRadius);
            l.Blur.MaskContrast = In(l.Blur.MaskContrast, 0f, 16f, d.Blur.MaskContrast);
            l.Blur.MaskBias = In(l.Blur.MaskBias, -1f, 1f, d.Blur.MaskBias);
            if (l.Blur.Polarity != MaskPolarity.BrightIsSharp && l.Blur.Polarity != MaskPolarity.BrightIsBlurred) l.Blur.Polarity = d.Blur.Polarity;
            l.Blur.Brightness = In(l.Blur.Brightness, 0f, 4f, d.Blur.Brightness);
            l.Blur.Saturation = In(l.Blur.Saturation, 0f, 4f, d.Blur.Saturation);
            l.Blur.Refraction = In(l.Blur.Refraction, -64f, 64f, d.Blur.Refraction);
            l.Blur.Chromatic = In(l.Blur.Chromatic, -16f, 16f, d.Blur.Chromatic);
            l.Blur.PyramidRadius = In(l.Blur.PyramidRadius, 0f, MaskedBlur.MaxRadius, d.Blur.PyramidRadius);
            l.Blur.Tint = In(l.Blur.Tint, 4f, d.Blur.Tint);
            l.Blur.Light = In(l.Blur.Light, 1f, d.Blur.Light);
            l.MaskHeight = Mathf.Clamp(l.MaskHeight, 16, 2160);
            return l;
        }

        private static float In(float value, float min, float max, float fallback) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);

        private static Color In(Color value, float max, Color fallback) =>
            new Color(In(value.r, 0f, max, fallback.r), In(value.g, 0f, max, fallback.g), In(value.b, 0f, max, fallback.b), 1f);

        [Serializable]
        private sealed class Holder { public CausticGlassLook Look; }

        /// <summary>The look as JSON (every field), to log, send and read back with <see cref="FromJson"/>.</summary>
        public string ToJson(bool pretty = true) => JsonUtility.ToJson(this, pretty);

        /// <summary>
        /// Reads a look from JSON; a field the text leaves out keeps <paramref name="fallback"/>'s value. Throws
        /// <see cref="ArgumentException"/> on text that is not JSON.
        /// </summary>
        public static CausticGlassLook FromJson(string json, CausticGlassLook fallback)
        {
            var holder = new Holder { Look = fallback };
            JsonUtility.FromJsonOverwrite("{\"Look\":" + json + "}", holder);
            return holder.Look;
        }
    }

    /// <summary>
    /// Moving frosted water glass over a picture: a <see cref="CausticsTexture"/> as the mask of a
    /// <see cref="MaskedBlurPass"/>. Call <see cref="Update"/> once a frame while it shows and enqueue
    /// <see cref="Pass"/> (for the world camera: <see cref="LookPasses.Add"/>). <see cref="Strength"/> fades it.
    /// </summary>
    public sealed class CausticGlass : IDisposable
    {
        public CausticGlassLook Look = CausticGlassLook.Default;
        /// <summary>0 (the picture unchanged) to 1 (the look in full): for fading in and out.</summary>
        public float Strength = 1f;

        public CausticsField Field { get; } = new CausticsField();
        public CausticsTexture Texture { get; private set; }
        public MaskedBlurPass Pass { get; } = new MaskedBlurPass();

        /// <summary>Whether this device can draw the look (callers keep their plain look when not).</summary>
        public static bool Supported => MaskedBlur.Supported && CausticsTexture.Material != null;

        /// <summary>
        /// Lane B129: allocates or resizes the caustics mask texture ahead of time (at boot or after a window resize)
        /// without drawing or registering <see cref="Pass"/>, so opening a menu or the room map allocates nothing.
        /// Returns true when a texture was created or resized.
        /// </summary>
        public bool Prepare(int width, int height)
        {
            if (width <= 0 || height <= 0 || !Supported) return false;
            var caustics = Look.Caustics;
            caustics.Aspect = (float)width / height;
            int lines = Mathf.Clamp(Mathf.RoundToInt(Look.MaskHeight * height / MaskedBlur.ReferenceHeight), 16, Mathf.Max(16, height));
            int columns = Mathf.Max(16, Mathf.RoundToInt(lines * caustics.Aspect));
            if (Texture != null && Texture.Width == columns && Texture.Height == lines) return false;
            Field.Settings = caustics;
            if (Texture == null) Texture = new CausticsTexture(Field, columns, lines, mips: false, wrap: TextureWrapMode.Mirror);
            else Texture.Resize(columns, lines);
            Pass.Mask = Texture.Texture;
            return true;
        }

        /// <summary>
        /// Brings the field, its texture and the pass up to date for a picture of this size. Allocates only when
        /// the size changes. <paramref name="animate"/> false leaves the field's clock alone (the caller sets it).
        /// </summary>
        public void Update(int width, int height, bool animate = true)
        {
            if (width <= 0 || height <= 0 || !Supported) return;
            var caustics = Look.Caustics;
            caustics.Aspect = (float)width / height;
            Field.Settings = caustics;
            int lines = Mathf.Clamp(Mathf.RoundToInt(Look.MaskHeight * height / MaskedBlur.ReferenceHeight), 16, Mathf.Max(16, height));
            int columns = Mathf.Max(16, Mathf.RoundToInt(lines * caustics.Aspect));
            if (Texture == null) Texture = new CausticsTexture(Field, columns, lines, mips: false, wrap: TextureWrapMode.Mirror);
            else Texture.Resize(columns, lines);
            // no redraw until the pattern has moved a pixel of the picture: it is slow, and the display may be fast
            Texture.MinStep = (float)lines / height;
            if (animate) Texture.Update();
            else Texture.Draw();
            Pass.Settings = Look.Blur.Faded(Strength);
            Pass.Mask = Texture.Texture;
        }

        public void Dispose()
        {
            LookPasses.Remove(Pass);
            Pass.Mask = null;
            Texture?.Dispose();
            Texture = null;
        }
    }
}
