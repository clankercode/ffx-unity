// FFXU (lane B281): setting, command-line override, and label for optional always-on Sensor.
namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Settings › Game › "Sensor: Off / Always on" (<see cref="UserSettings.AlwaysSensor"/>, default Off).
    /// When enabled, targeting a single fiend behaves as if a party member with Sensor is active (display-only;
    /// fiends hidden from Sensor still require Scan). Command line: <c>--always-sensor=on|off</c> (or
    /// <c>--always-sensor</c>).
    /// </summary>
    public static class AlwaysSensor
    {
        public const string OnLabel = "Always on";
        public const string OffLabel = "Off";

        /// <summary>Command-line override (<c>--always-sensor=on|off</c> or <c>--always-sensor</c>), read once per run, or null.</summary>
        internal static readonly bool? Forced = ResolveOverride(GameSettings.Arg("always-sensor"), GameSettings.Flag("always-sensor"));

        /// <summary>Parses <c>--always-sensor=on|off</c> (<c>true</c>/<c>false</c>/<c>1</c>/<c>0</c>, null if unset/unknown).</summary>
        public static bool? Parse(string arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null,
        };

        /// <summary>Resolves the CLI override from <c>--always-sensor=...</c> or bare <c>--always-sensor</c>; null when unset.</summary>
        public static bool? ResolveOverride(string arg, bool flag = false) =>
            Parse(arg) ?? (flag ? true : (bool?)null);

        /// <summary>Effective always-on Sensor state given a saved <see cref="UserSettings.AlwaysSensor"/> value and optional CLI override.</summary>
        public static bool IsEnabled(bool saved, string arg, bool flag = false) =>
            ResolveOverride(arg, flag) ?? saved;

        /// <summary>Whether always-on Sensor is active right now (read live by <see cref="Ui"/>).</summary>
        internal static bool Active => Forced ?? UserSettings.Current.AlwaysSensor;

        /// <summary>Display label for Settings › Game › Sensor.</summary>
        public static string Label(bool enabled) => enabled ? OnLabel : OffLabel;
    }
}
