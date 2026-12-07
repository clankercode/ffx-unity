// FFXU (lane B59, intro-fire): settings and --fire=off|on switch for the Remastered fire look.
#nullable enable
using System;

namespace FFXU.Runtime.Looks.Fire
{
    public static class FireLook
    {
        public const string Setting = "fire";

        /// <summary>Command-line override from <c>--fire=off|on</c>, parsed once at startup.</summary>
        public static readonly bool? Forced = Parse(GameSettings.Arg("fire"));

        /// <summary>Runtime override for self-tests and benchmarks (null: use <see cref="Forced"/> / settings).</summary>
        internal static bool? Override;

        /// <summary>
        /// Lane B136: whether Remastered fires take the hue the game's fire shows (Remiem's blue-violet brazier) or
        /// stay the flame ramp's orange (the default, until the owner decides: OWNER-CHECKS 127).
        /// <c>--fire-hue=game</c> turns it on, <c>--fire-hue=orange</c> off.
        /// </summary>
        internal static bool MeasuredHue = ParseHue(GameSettings.Arg("fire-hue"));

        internal static bool ParseHue(string? arg) =>
            arg != null && (arg.Equals("game", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("measured", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("on", StringComparison.OrdinalIgnoreCase));

        public static bool? Parse(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("classic", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("false", StringComparison.OrdinalIgnoreCase)
                || arg == "0") return false;
            if (arg.Equals("on", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("remastered", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("true", StringComparison.OrdinalIgnoreCase)
                || arg == "1") return true;
            return null;
        }

        public static bool Effective(bool? forced, bool forceClassic, bool remasteredEffects) =>
            !forceClassic && remasteredEffects && (forced ?? true);

        /// <summary>Whether the Remastered fire look is active this frame (always false under Classic).</summary>
        public static bool On => Effective(Override ?? Forced, LiveLook.Classic, UserSettings.Current.RemasteredEffects);
    }
}
