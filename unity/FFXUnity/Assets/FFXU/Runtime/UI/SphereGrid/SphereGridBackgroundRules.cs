#nullable enable
using System;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>
    /// Decides whether the Sphere Grid renders FFX's vanilla deep-space cosmos background instead of sharing the
    /// Remastered field menu backdrop. Controlled by Settings › Interface › "Vanilla sphere grid bg" (default Off)
    /// and optionally pinned for a run by <c>--vanilla-sphere-grid-bg=on|off</c>.
    /// </summary>
    internal static class SphereGridBackgroundRules
    {
        private const string ArgName = "vanilla-sphere-grid-bg";
        private const string OnLabel = "On";
        private const string OffLabel = "Off";

        // Parsed once from process arguments so Active() and OptionsPanel.Refresh allocate 0 B per frame.
        private static bool _cliParsed;
        private static bool? _cliOverride;

        /// <summary>EditMode tests: overrides <see cref="Active"/> without modifying settings or process args.</summary>
        internal static bool? TestOverride;

        internal static bool? CliOverride
        {
            get
            {
                if (!_cliParsed)
                {
                    _cliOverride = Parse(GameSettings.Arg(ArgName));
                    _cliParsed = true;
                }
                return _cliOverride;
            }
        }

        internal static bool CliPinned => CliOverride.HasValue;

        internal static bool? Parse(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "1", StringComparison.Ordinal))
                return true;
            if (string.Equals(raw, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "0", StringComparison.Ordinal))
                return false;
            return null;
        }

        internal static bool Enabled(bool setting, bool? cliOverride) => cliOverride ?? setting;

        internal static bool Active() =>
            TestOverride ?? Enabled(UserSettings.Current.VanillaSphereGridBackground, CliOverride);

        internal static string Label(bool setting, bool? cliOverride) =>
            Enabled(setting, cliOverride) ? OnLabel : OffLabel;

        internal static void ResetForTest()
        {
            TestOverride = null;
        }
    }
}
