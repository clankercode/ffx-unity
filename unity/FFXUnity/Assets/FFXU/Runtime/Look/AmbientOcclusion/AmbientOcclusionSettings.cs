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
        /// <summary>Default in Remastered (full-res Source: Depth after opaques adds ~0.11 ms GPU at 1080p).</summary>
        public const bool DefaultEnabled = true;

        /// <summary>Short Graphics Settings note describing effect and measured GPU cost.</summary>
        public const string CostNote = "Soft contact shadows in corners and under characters (~0.11 ms GPU at 1080p); off in Classic.";

        /// <summary>Effective SSAO state under the active look: Classic is always Off.</summary>
        public static bool Effective(bool setting, bool classic) => !classic && setting;

        /// <summary>Display label for Settings › Graphics › Ambient occlusion.</summary>
        public static string Label(bool setting, bool classic, bool commandLine) =>
            classic ? "Off (Classic look)" : (setting ? "On" : "Off") + (commandLine ? " (this run)" : "");

        /// <summary>Parses a <c>--ao=</c> or <c>--ssao=</c> token; returns false when null, empty, or unknown.</summary>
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
                case "high":
                case "low":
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

        /// <summary>Parses <paramref name="value"/> or returns <paramref name="fallback"/> when absent or unknown.</summary>
        public static bool Parse(string? value, bool fallback) =>
            TryParse(value, out bool parsed) ? parsed : fallback;

        /// <summary>Command-line override for this run (<c>--ao=</c> or <c>--ssao=</c>), or null when unset.</summary>
        public static bool? CommandLineOverride() =>
            TryParse(GameSettings.Arg("ao") ?? GameSettings.Arg("ssao"), out bool v) ? v : (bool?)null;
    }
}
