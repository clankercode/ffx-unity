using System;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>What shows behind the Esc menu (Interface, "Menu background").</summary>
    public enum MenuBackground
    {
        /// <summary>Moving frosted water glass: the caustics field driving the blur.</summary>
        Glass = 0,
        /// <summary>The plain blurred still.</summary>
        Blur = 1,
        /// <summary>The picture dimmed, with no blur.</summary>
        Dim = 2,
    }

    /// <summary>
    /// The menu background's settings (a field of <c>UserSettings</c>). For one run on the command line:
    /// <c>--menu-background=glass|blur|dim</c>, <c>--menu-glass-polarity=sharp|blurred</c> and
    /// <c>--menu-glass=JSON</c> (a look, as the Developer page's "Copy as JSON" writes it).
    /// </summary>
    [Serializable]
    public sealed class MenuBackgroundSettings
    {
        public static readonly string[] ModeNames = { "Glass", "Blur", "Dim" };

        public MenuBackground Mode = MenuBackground.Glass;
        /// <summary>
        /// Whether <see cref="CustomGlass"/> replaces the built-in look. Off until the look is changed (the
        /// Developer page), so a later, better default reaches everyone who never tuned it.
        /// </summary>
        public bool Custom;
        public CausticGlassLook CustomGlass = CausticGlassLook.Default;

        /// <summary>The glass look in use: the tuned one, or the built-in default (bright = sharp).</summary>
        public CausticGlassLook Glass
        {
            get => Custom ? CustomGlass : CausticGlassLook.Default;
            set { CustomGlass = value.Clamped(); Custom = !CustomGlass.Equals(CausticGlassLook.Default); }
        }

        /// <summary>Back to the built-in look.</summary>
        public void ResetGlass() { Custom = false; CustomGlass = CausticGlassLook.Default; }

        public void Clamp()
        {
            if (Mode < MenuBackground.Glass || Mode > MenuBackground.Dim) Mode = MenuBackground.Glass;
            CustomGlass = CustomGlass.Clamped();
            // (a tuning view, never a saved look)
            CustomGlass.Blur.ShowAmount = false;
        }

        /// <summary>These settings with the run's command-line overrides.</summary>
        public MenuBackgroundSettings WithOverrides(Func<string, string> arg)
        {
            var run = (MenuBackgroundSettings)MemberwiseClone();
            switch (arg("menu-background"))
            {
                case "glass": run.Mode = MenuBackground.Glass; break;
                case "blur": run.Mode = MenuBackground.Blur; break;
                case "dim": run.Mode = MenuBackground.Dim; break;
            }
            string json = arg("menu-glass");
            if (!string.IsNullOrEmpty(json))
            {
                try { run.Glass = CausticGlassLook.FromJson(json, run.Glass); }
                catch (ArgumentException) { Debug.LogWarning("ffx: --menu-glass is not a look's JSON; ignored"); }
            }
            string polarity = arg("menu-glass-polarity");
            if (polarity == "sharp" || polarity == "blurred")
            {
                var look = run.Glass;
                look.Blur.Polarity = polarity == "sharp" ? MaskPolarity.BrightIsSharp : MaskPolarity.BrightIsBlurred;
                run.Glass = look;
            }
            run.Clamp();
            return run;
        }
    }
}
