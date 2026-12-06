// FFXU (lane B101, dev-panel-scale): readable, slowly growing scale for the developer overlays (F12, Shift+F12, F9).
#nullable enable
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// Scale rule for dense developer overlay panels (<see cref="StateOverlay"/> F12 / Shift+F12 and
    /// <see cref="FpsOverlay"/> F9). Keeps the 060 1:1 size up to 1080p height and grows slowly with the window
    /// height (square root of the height ratio), multiplied by the Settings › Developer "Developer panel size" choice.
    /// Panels stay in <see cref="PanelScaleMode.ConstantPixelSize"/> so text renders sharply at the panel's scale,
    /// pointer hit-testing stays native, and <see cref="UI.SafeArea"/> clamps their box to the B11 safe area.
    /// </summary>
    public static class DevPanelScale
    {
        public const string Section = "Developer panels";
        public const string RowName = "Developer panel size";
        public const float ReferenceHeight = 1080f;
        public const float MinBaseScale = 1f;
        public const float MaxBaseScale = 2f;
        public const float DefaultMultiplier = 1f;
        public static readonly float[] Multipliers = { 0.75f, 1f, 1.25f, 1.5f };
        public static readonly string[] ChoiceNames = { "75%", "100%", "125%", "150%" };

        private static bool _parsedArg;
        private static float? _argMultiplier;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            _parsedArg = false;
            _argMultiplier = null;
        }

        /// <summary>
        /// Base scale before the user's size multiplier: 1.0 up to 1080p height, then <c>sqrt(height / 1080)</c>,
        /// capped at <see cref="MaxBaseScale"/>.
        /// Examples: 1920×1080 → 1.00, 2580×1343 → 1.115, 2560×1440 → 1.155, 3840×2160 → 1.414.
        /// </summary>
        public static float BaseScale(int screenWidth, int screenHeight)
        {
            if (screenHeight <= 0 || screenWidth <= 0) return MinBaseScale;
            float ratio = screenHeight / ReferenceHeight;
            if (ratio <= 1f) return MinBaseScale;
            return Mathf.Clamp(Mathf.Sqrt(ratio), MinBaseScale, MaxBaseScale);
        }

        /// <summary>Effective panel scale for a window of <paramref name="screenWidth"/>×<paramref name="screenHeight"/>
        /// with the chosen <paramref name="multiplier"/> (clamped to the supported range).</summary>
        public static float For(int screenWidth, int screenHeight, float multiplier = DefaultMultiplier) =>
            BaseScale(screenWidth, screenHeight) * ClampMultiplier(multiplier);

        /// <summary>Clamps a stored or parsed multiplier to the supported range [0.75, 1.5].</summary>
        public static float ClampMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier) || multiplier <= 0f) return DefaultMultiplier;
            return Mathf.Clamp(multiplier, Multipliers[0], Multipliers[Multipliers.Length - 1]);
        }

        /// <summary>The nearest choice index in <see cref="Multipliers"/> for <paramref name="multiplier"/>.</summary>
        public static int ChoiceIndex(float multiplier)
        {
            float clamped = ClampMultiplier(multiplier);
            int best = 0;
            float bestDiff = Mathf.Abs(Multipliers[0] - clamped);
            for (int i = 1; i < Multipliers.Length; i++)
            {
                float diff = Mathf.Abs(Multipliers[i] - clamped);
                if (diff < bestDiff) { best = i; bestDiff = diff; }
            }
            return best;
        }

        /// <summary>Parses a command-line <c>--dev-panel-scale=</c> value (e.g. <c>75%</c>, <c>125%</c>, <c>0.75</c>, <c>1.25</c>).</summary>
        public static float? ParseMultiplier(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string s = value!.Trim();
            bool percent = s.EndsWith("%", StringComparison.Ordinal);
            if (percent) s = s.Substring(0, s.Length - 1).Trim();
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                || float.IsNaN(parsed) || float.IsInfinity(parsed) || parsed <= 0f)
                return null;
            if (percent || parsed >= 25f) parsed /= 100f;
            return ClampMultiplier(parsed);
        }

        /// <summary>The run's command-line override (<c>--dev-panel-scale=</c>), parsed once, or null.</summary>
        public static float? CommandLineMultiplier
        {
            get
            {
                if (!_parsedArg)
                {
                    _parsedArg = true;
                    _argMultiplier = ParseMultiplier(GameSettings.Arg("dev-panel-scale"));
                }
                return _argMultiplier;
            }
        }

        /// <summary>The active multiplier for this run (command-line override over the saved setting).</summary>
        public static float ActiveMultiplier() =>
            CommandLineMultiplier ?? ClampMultiplier(UserSettings.Current.DeveloperPanelScale);

        /// <summary>Applies <see cref="PanelScaleMode.ConstantPixelSize"/> and the computed scale to <paramref name="panel"/>.</summary>
        public static void Apply(PanelSettings? panel, int screenWidth, int screenHeight) =>
            Apply(panel, screenWidth, screenHeight, ActiveMultiplier());

        /// <summary>Applies <see cref="PanelScaleMode.ConstantPixelSize"/> and the computed scale for an explicit multiplier.</summary>
        public static void Apply(PanelSettings? panel, int screenWidth, int screenHeight, float multiplier)
        {
            if (panel == null) return;
            if (panel.scaleMode != PanelScaleMode.ConstantPixelSize)
                panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            float scale = For(screenWidth, screenHeight, multiplier);
            if (Mathf.Abs(panel.scale - scale) > 1e-4f)
                panel.scale = scale;
        }

        /// <summary>Registers Settings › Developer › "Developer panel size" (replacing any previous registration).</summary>
        public static void RegisterDeveloperRow(Func<UserSettings> settings, Action? changed = null, float? commandLineOverride = null)
        {
            DeveloperPage.Remove(Section);
            DeveloperPage.Add(Section, RowName,
                () =>
                {
                    float? forced = commandLineOverride ?? CommandLineMultiplier;
                    string name = ChoiceNames[ChoiceIndex(forced ?? settings().DeveloperPanelScale)];
                    return forced.HasValue ? name + "  (command line)" : name;
                },
                direction =>
                {
                    if ((commandLineOverride ?? CommandLineMultiplier).HasValue) return;
                    int next = ((ChoiceIndex(settings().DeveloperPanelScale) + Math.Sign(direction)) % Multipliers.Length + Multipliers.Length) % Multipliers.Length;
                    settings().DeveloperPanelScale = Multipliers[next];
                    changed?.Invoke();
                });
        }
    }
}
