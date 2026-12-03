using System;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The menu glass on the options' Developer page: every value of the look, live, with "Reset to defaults" and
    /// "Copy as JSON". The rows read and write a <see cref="MenuBackgroundSettings"/> through
    /// <paramref name="settings"/>, so whatever shows the glass sees each change on its next frame.
    /// </summary>
    public static class CausticGlassDeveloperRows
    {
        public const string Section = "Menu glass";
        private static readonly string[] Polarities = { "Bright = sharp", "Bright = blurred" };

        /// <summary>
        /// Adds the rows (replacing any added before). <paramref name="changed"/> runs after each change (to
        /// save); it may be null.
        /// </summary>
        public static void Register(Func<MenuBackgroundSettings> settings, Action changed = null)
        {
            DeveloperPage.Remove(Section);
            CausticGlassLook Get() => settings().Glass;
            void Set(CausticGlassLook look) { settings().Glass = look; changed?.Invoke(); }
            void Number(string name, Func<CausticGlassLook, float> get, Func<CausticGlassLook, float, CausticGlassLook> set,
                float min, float max, float step, string format = "0.##", string unit = "") =>
                DeveloperPage.Number(Section, name, () => get(Get()), v => Set(set(Get(), v)), min, max, step, format, unit);

            DeveloperPage.Choice(Section, "Polarity", Polarities, () => (int)Get().Blur.Polarity,
                v => { var l = Get(); l.Blur.Polarity = (MaskPolarity)v; Set(l); });
            Number("Minimum blur", l => l.Blur.MinRadius, (l, v) => { l.Blur.MinRadius = v; return l; }, 0, 24, .5f, "0.#", " px");
            Number("Maximum blur", l => l.Blur.MaxRadius, (l, v) => { l.Blur.MaxRadius = v; return l; }, 0, 48, 1, "0.#", " px");
            Number("Caustics scale", l => l.Caustics.Scale, (l, v) => { l.Caustics.Scale = v; return l; }, .5f, 6, .25f);
            Number("Caustics speed", l => l.Caustics.Speed, (l, v) => { l.Caustics.Speed = v; return l; }, 0, 2, .05f);
            Number("Caustics sharpness", l => l.Caustics.Sharpness, (l, v) => { l.Caustics.Sharpness = v; return l; }, 0, 1, .05f);
            Number("Caustics contrast", l => l.Caustics.Contrast, (l, v) => { l.Caustics.Contrast = v; return l; }, .5f, 3, .1f);
            Number("Refraction", l => l.Blur.Refraction, (l, v) => { l.Blur.Refraction = v; return l; }, 0, 24, 1, "0.#", " px");
            Number("Chromatic offset", l => l.Blur.Chromatic, (l, v) => { l.Blur.Chromatic = v; return l; }, 0, 6, .5f, "0.#", " px");
            Number("Tint hue", l => TintHue(l.Blur.Tint), (l, v) => { l.Blur.Tint = Tint(v, TintStrength(l.Blur.Tint)); return l; }, 0, 345, 15, "0", "°");
            Number("Tint strength", l => TintStrength(l.Blur.Tint), (l, v) => { l.Blur.Tint = Tint(TintHue(l.Blur.Tint), v); return l; }, 0, .5f, .05f);
            Number("Light", l => l.Blur.Light.g, (l, v) => { l.Blur.Light = LightOf(v); return l; }, 0, .08f, .004f, "0.000");
            DeveloperPage.Toggle(Section, "Show blur amount", () => Get().Blur.ShowAmount,
                v => { var l = Get(); l.Blur.ShowAmount = v; Set(l); });
            DeveloperPage.Button(Section, "Reset to defaults", "Reset", () => { settings().ResetGlass(); changed?.Invoke(); });
            DeveloperPage.Button(Section, "Copy as JSON", "Copy", () => Copy(Get()));
        }

        /// <summary>
        /// Writes the look to the log on one line (and to the clipboard), to send: <c>--menu-glass=</c> and
        /// <c>--look-json=</c> read it back.
        /// </summary>
        public static string Copy(CausticGlassLook look)
        {
            look.Blur.ShowAmount = false;
            string json = look.ToJson(pretty: false);
            Debug.Log("ffx menu glass: " + json);
            GUIUtility.systemCopyBuffer = json;
            return json;
        }

        // The tint as a hue and a strength: white with none, towards the pure hue with more. A tint this page made
        // has a value of 1, so the two numbers give the colour back.
        public static float TintHue(Color tint)
        {
            Color.RGBToHSV(tint, out float h, out float s, out _);
            return s <= 1e-4f ? 0 : Mathf.Round(h * 360f) % 360f;
        }

        public static float TintStrength(Color tint)
        {
            Color.RGBToHSV(tint, out _, out float s, out _);
            return s;
        }

        public static Color Tint(float hueDegrees, float strength)
        {
            var c = Color.HSVToRGB(Mathf.Repeat(hueDegrees, 360f) / 360f, Mathf.Clamp01(strength), 1f);
            c.a = 1f;
            return c;
        }

        /// <summary>The trace of light for a brightness: slightly cool, as the default look's is.</summary>
        public static Color LightOf(float green) => new Color(green * .875f, green, green * 1.0625f, 1f);
    }
}
