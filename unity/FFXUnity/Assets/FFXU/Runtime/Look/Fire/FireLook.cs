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

        /// <summary>Lane B161: live count of active Remastered fires (including campfire, environmental, and weapon fires).</summary>
        public static int ActiveFires => FireRuntime.Instance?.Fire?.ActiveFires ?? 0;
        /// <summary>Lane B161: live count of active battle weapons/gear burning with Remastered fire.</summary>
        public static int ActiveWeaponFires => FireRuntime.Instance?.ActiveWeaponFires ?? 0;

        /// <summary>Lane B161: whether Remastered battle weapon/gear fire is enabled (always off under Classic).</summary>
        public static bool WeaponFireEnabled { get; set; } = true;
        public static bool WeaponFireOn => On && WeaponFireEnabled;

        /// <summary>
        /// Lane B178: per kind of burning gear, Remastered flames (true) or the game's own sprites (false). A blade
        /// (sword, staff, spear) burns along its line; compact gear (Lulu's dolls, Wakka's ball) gets one plume.
        /// <c>--weapon-fire=blade|gear|all|none</c> picks the kinds for a run; mods set them with <c>ffxu.fire.tune</c>.
        /// </summary>
        public static bool BladeFireEnabled { get; set; } = KindDefault("blade");
        public static bool GearFireEnabled { get; set; } = KindDefault("gear");

        internal static bool KindDefault(string kind) => ParseKinds(GameSettings.Arg("weapon-fire"), kind);

        /// <summary>
        /// Lane B253: how a burning blade is drawn Remastered. <see cref="BladeFireStyle.Sheet"/> (the default): one
        /// continuous sheet of fire along the whole blade, rising from its edge and trailing the swing.
        /// <see cref="BladeFireStyle.Plumes"/>: lane B178's row of up to 4 upright plumes. <c>--blade-fire-style=sheet|plumes</c>;
        /// mods set it with <c>ffxu.fire.tune{blade_style="sheet"|"plumes"}</c>.
        /// </summary>
        public static BladeFireStyle BladeStyle { get; set; } = StyleDefault();

        internal static BladeFireStyle StyleDefault() => ParseStyle(GameSettings.Arg("blade-fire-style")) ?? BladeFireStyle.Sheet;

        /// <summary>Lane B253: <c>sheet</c> or <c>plumes</c> (any case); null for anything else.</summary>
        internal static BladeFireStyle? ParseStyle(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            if (arg.Equals("sheet", StringComparison.OrdinalIgnoreCase)) return BladeFireStyle.Sheet;
            if (arg.Equals("plumes", StringComparison.OrdinalIgnoreCase)) return BladeFireStyle.Plumes;
            return null;
        }

        /// <summary>Whether <paramref name="kind"/> (blade or gear) burns Remastered under <c>--weapon-fire=ARG</c> (null: all).</summary>
        internal static bool ParseKinds(string? arg, string kind)
        {
            if (string.IsNullOrEmpty(arg) || arg.Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
            if (arg.Equals("none", StringComparison.OrdinalIgnoreCase) || arg.Equals("classic", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var part in arg.Split(','))
                if (part.Trim().Equals(kind, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// Lane B161: safe runtime tuning multipliers for Remastered fire brightness (0.5..1.5, default 1) and
        /// flame temperature/warmth scale (0.75..1.25, default 1), exposed cleanly to Lua mods and reset on unload.
        /// </summary>
        public static float BrightnessScale
        {
            get => _brightnessScale;
            set => _brightnessScale = float.IsNaN(value) || float.IsInfinity(value) ? 1f : Math.Min(1.5f, Math.Max(0.5f, value));
        }
        public static float WarmthScale
        {
            get => _warmthScale;
            set => _warmthScale = float.IsNaN(value) || float.IsInfinity(value) ? 1f : Math.Min(1.25f, Math.Max(0.75f, value));
        }
        private static float _brightnessScale = 1f;
        private static float _warmthScale = 1f;

        /// <summary>Resets runtime tuning overrides back to defaults (used on mod unload/reload and tests).</summary>
        public static void ResetTuning()
        {
            WeaponFireEnabled = true;
            BladeFireEnabled = KindDefault("blade");
            GearFireEnabled = KindDefault("gear");
            BladeStyle = StyleDefault();
            _brightnessScale = 1f;
            _warmthScale = 1f;
        }
    }

    /// <summary>Lane B253: how a burning blade is drawn Remastered (see <see cref="FireLook.BladeStyle"/>).</summary>
    public enum BladeFireStyle : byte
    {
        Sheet,
        Plumes,
    }
}
