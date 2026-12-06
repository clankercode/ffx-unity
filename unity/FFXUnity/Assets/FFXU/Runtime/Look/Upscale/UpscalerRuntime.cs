using System;
using UnityEngine;

namespace FFXU.Runtime.Looks.Upscale
{
    /// <summary>
    /// Process-wide live upscaler state: bridges Settings/CLI overrides, MovieUpscaler, and GameUpscalePass.
    /// </summary>
    public static class UpscalerRuntime
    {
        private static UpscaleSettings _active = new UpscaleSettings();
        private static UpscaleSettings _override;

        /// <summary>
        /// Optional explicit target size override for movies (used by self-tests/benchmarks to render 1440p
        /// offscreen on a 1080p display without resizing the window). Zero means follow the display.
        /// </summary>
        internal static Vector2Int MovieTargetOverride;

        /// <summary>Fired whenever the effective upscaler settings change.</summary>
        public static event Action<UpscaleSettings> Changed;

        /// <summary>Current effective upscaler settings (live override wins over saved/CLI settings).</summary>
        public static UpscaleSettings Effective => _override ?? _active;

        private static readonly int ApplySlot = LiveLookProfile.Register("FFXU.LiveLook.Upscale");

        /// <summary>Applies the current effective settings (from UserSettings / OptionsPanel).</summary>
        public static void Apply(UpscaleSettings settings)
        {
            using (LiveLookProfile.Enter(ApplySlot))
            {
                var next = settings != null ? settings.Clone() : new UpscaleSettings();
                next.Clamp();
                _active = next;
                Changed?.Invoke(Effective);
            }
        }

        /// <summary>Sets or clears a temporary runtime override (used by self-tests and A/B comparisons).</summary>
        internal static void SetOverride(UpscaleSettings settings)
        {
            if (settings != null)
            {
                var copy = settings.Clone();
                copy.Clamp();
                _override = copy;
            }
            else
            {
                _override = null;
            }
            Changed?.Invoke(Effective);
        }
    }
}
