// FFXU: setting, command-line override, and label for optional full-party AP share.
namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Settings › Game › "AP share: Off / On" (<see cref="UserSettings.ApShare"/>, default Off).
    /// When enabled, every eligible party member receives battle AP at the end of battle as if they
    /// had participated. Command line: <c>--ap-share=on|off</c> (or <c>--ap-share</c>).
    /// </summary>
    public static class ApShare
    {
        public const string OnLabel = "On";
        public const string OffLabel = "Off";

        /// <summary>Command-line override (<c>--ap-share=on|off</c> or <c>--ap-share</c>), read once per run, or null.</summary>
        internal static readonly bool? Forced = ResolveOverride(GameSettings.Arg("ap-share"), GameSettings.Flag("ap-share"));

        /// <summary>Parses <c>--ap-share=on|off</c> (<c>true</c>/<c>false</c>/<c>1</c>/<c>0</c>, null if unset/unknown).</summary>
        public static bool? Parse(string arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null,
        };

        /// <summary>Resolves the CLI override from <c>--ap-share=...</c> or bare <c>--ap-share</c>; null when unset.</summary>
        public static bool? ResolveOverride(string arg, bool flag = false) =>
            Parse(arg) ?? (flag ? true : (bool?)null);

        /// <summary>Effective AP share state given a saved <see cref="UserSettings.ApShare"/> value and optional CLI override.</summary>
        public static bool IsEnabled(bool saved, string arg, bool flag = false) =>
            ResolveOverride(arg, flag) ?? saved;

        /// <summary>Whether AP share is active right now (read live by <see cref="Ui"/>).</summary>
        internal static bool Active => Forced ?? UserSettings.Current.ApShare;

        /// <summary>Display label for Settings › Game › AP share.</summary>
        public static string Label(bool enabled) => enabled ? OnLabel : OffLabel;
    }
}
