namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B16 (pickup-toasts): whether what a chest gives shows as a toast (the game's "Obtained X!" window closed at
    /// once) or as the game's own window. The Game page's "Item pickups" (<see cref="UserSettings.ClassicPickups"/>,
    /// default Toast); the Classic look (<c>--look=classic</c>, the sweep, or F7 while playing) keeps the game's own
    /// unless <c>--pickups=toast</c> asks for the toast; <c>--pickups=classic</c> forces the game's own.
    /// </summary>
    internal static class PickupToasts
    {
        /// <summary>
        /// This run's override, or null: <c>--pickups=toast|classic</c>, else Classic under <c>--look=classic</c>. Read
        /// once (the command line doesn't change), so <see cref="Active"/> allocates nothing per frame.
        /// </summary>
        internal static readonly bool? Forced = Override(GameSettings.Arg("pickups"), Looks.LiveLook.ClassicOnly);

        internal static bool? Override(string arg, bool forceClassic) => arg switch
        {
            "toast" or "toasts" or "on" => true,
            "classic" or "off" => false,
            _ => forceClassic ? false : (bool?)null,
        };

        /// <summary>Whether the toasts replace the game's window now (read each frame: the menu can flip it).</summary>
        internal static bool Active => Forced ?? (!Looks.LiveLook.Classic && !UserSettings.Current.ClassicPickups);
    }
}
