// FFXU (lane B124, ssao-normals): Ambient occlusion setting rules, CLI parsing, and Classic-look gating.
#nullable enable
using System;

namespace FFXU.Runtime.Looks.AmbientOcclusion
{
    /// <summary>
    /// Settings › Graphics › Ambient occlusion (<see cref="UserSettings.AmbientOcclusion"/>,
    /// <c>--ao=on|off</c> or <c>--ssao=on|off</c>). Remastered only: Classic (<see cref="LiveLook.Classic"/>)
    /// always forces SSAO off so the game's picture stays bit-exact and free of prepass/SSAO cost.
    /// </summary>
    public static class AmbientOcclusionSettings
    {
        /// <summary>
        /// Default in Remastered: full-res, after opaques, reading the meshes' own normals (Source: DepthNormals, lane B143;
        /// Source: Depth drew every triangle's facet). On test-box at 1861x1024 it adds ~0.2 ms GPU and ~0.1 ms render thread.
        /// </summary>
        public const bool DefaultEnabled = true;

        /// <summary>Short Graphics Settings note describing effect and measured GPU cost.</summary>
        public const string CostNote = "Soft contact shadows in corners and under characters (~0.2 ms GPU at 1080p); off in Classic.";

        /// <summary>Effective SSAO state under the active look: Classic is always Off.</summary>
        public static bool Effective(bool setting, bool classic) => !classic && setting;

        /// <summary>Display label for Settings › Graphics › Ambient occlusion.</summary>
        public static string Label(bool setting, bool classic, bool commandLine) =>
            classic ? "Off (Classic look)" : (setting ? "On" : "Off") + (commandLine ? " (this run)" : "");

        /// <summary>
        /// Parses a <c>--ao=</c> or <c>--ssao=</c> token; returns false when null, empty, or unknown. The setting is
        /// on or off: there are no quality levels, so <c>low</c> and <c>high</c> are unknown (lane B130: both used to
        /// mean On, which promised a choice that did not exist).
        /// </summary>
        public static bool TryParse(string? value, out bool enabled)
        {
            enabled = false;
            if (string.IsNullOrWhiteSpace(value)) return false;
            switch (value.Trim().ToLowerInvariant())
            {
                case "on":
                case "1":
                case "true":
                case "yes":
                    enabled = true;
                    return true;
                case "off":
                case "0":
                case "false":
                case "no":
                case "none":
                    enabled = false;
                    return true;
                default:
                    return false;
            }
        }

        private static string? _warnedValue;
        private static bool _warnedFallback;

        /// <summary>Parses <paramref name="value"/> or returns <paramref name="fallback"/> when absent or unknown (an
        /// unknown value is logged once per distinct value/fallback so repeated settings reads do not spam the log).</summary>
        public static bool Parse(string? value, bool fallback)
        {
            if (TryParse(value, out bool parsed)) return parsed;
            if (!string.IsNullOrWhiteSpace(value) && (_warnedValue != value || _warnedFallback != fallback))
            {
                _warnedValue = value;
                _warnedFallback = fallback;
                UnityEngine.Debug.LogWarning($"ffx: --ao={value} is not on or off; ambient occlusion keeps its setting ({(fallback ? "On" : "Off")})");
            }
            return fallback;
        }

        /// <summary>Tests: clear the deduplication state for unknown <c>--ao=</c> warnings.</summary>
        internal static void ResetWarningForTest() => _warnedValue = null;

        /// <summary>Command-line override for this run (<c>--ao=</c> or <c>--ssao=</c>), or null when unset.</summary>
        public static bool? CommandLineOverride() =>
            TryParse(GameSettings.Arg("ao") ?? GameSettings.Arg("ssao"), out bool v) ? v : (bool?)null;
    }
}
