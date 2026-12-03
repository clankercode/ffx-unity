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
