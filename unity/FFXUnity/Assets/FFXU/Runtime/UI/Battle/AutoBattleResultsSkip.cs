// FFXU (lane B411, auto-battle-results): with auto battle on, the battle results go on by themselves.
#nullable enable
using FFXU.Api;
namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B411: Settings › Game › "Skip battle results in auto battle: Off / On" (default On). While auto battle is
    /// on (F4: the game's own flag, read as the booster panel reads it) and the row is On, the battle results go on by
    /// themselves: Confirm is tapped where the game's results controller (<c>TkBtlEndCtrl</c> on <c>g_BtlEnd_State</c>)
    /// reads it, through <see cref="EmptyResultsSkip"/>'s one step-and-tap seam (lane B402). Nothing in the game's
    /// memory is written, and nothing the player must answer is tapped.
    /// <para>
    /// Command line: <c>--auto-battle-results=on|off</c>. A run that ends itself or loads a developer save has it Off
    /// unless asked, as the tutorial skip does: those runs tap Confirm themselves.
    /// </para>
    /// </summary>
    internal static class AutoBattleResultsSkip
    {
        public const string ArgName = "auto-battle-results";
        /// <summary>The Settings › Game row's name.</summary>
        public const string RowName = "Skip battle results in auto battle";
        /// <summary>The row's description line (lane B406: at most 120 characters).</summary>
        public const string Description = "With auto battle on, the results' pages and counts go on by themselves; a choice still waits for you.";

        /// <summary>
        /// This run's value when the run fixes it: the command line's (<c>--auto-battle-results=on|off</c>), else Off for a
        /// run that ends itself or loads a developer save; null when the saved row decides.
        /// </summary>
        internal static readonly bool? Forced = ResolveOverride(GameSettings.Arg(ArgName))
            ?? (UserSettings.Automated ? false : (bool?)null);

        /// <summary>Parses <c>--auto-battle-results=on|off</c> (<c>true</c>/<c>false</c>/<c>1</c>/<c>0</c>; null if unset or unknown).</summary>
        public static bool? Parse(string arg) => arg?.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null,
        };

        /// <summary>The command line's <c>--auto-battle-results=...</c>; null when it is not given.</summary>
        public static bool? ResolveOverride(string arg) => Parse(arg);

        /// <summary>The row's value for a run: the command line's, else the saved one.</summary>
        public static bool IsEnabled(bool saved, string arg) => ResolveOverride(arg) ?? saved;

        /// <summary>Whether the row is on right now (read live, once per decoded snapshot).</summary>
        internal static bool Active => Forced ?? UserSettings.Current.SkipResultsInAutoBattle;

        /// <summary>Whether the results go on by themselves: auto battle is on and the row is On.</summary>
        internal static bool Wanted(bool autoBattle, bool setting) => autoBattle && setting;

        /// <summary><see cref="Wanted"/> with the row as it is now.</summary>
        internal static bool ActiveFor(bool autoBattle) => autoBattle && Active;

        /// <summary>The AP count's wait: Confirm finishes the count.</summary>
        internal const uint ApCountState = 0xc;
        /// <summary>The AP page's wait: Confirm leaves the page (a level-up's entries included).</summary>
        internal const uint ApPageState = 0xe;
        /// <summary>The gil panel's wait (the page shown when there is no AP page).</summary>
        internal const uint GilPanelState = 0x13;
        /// <summary>The gil count's wait: Confirm finishes the count.</summary>
        internal const uint GilCountState = 0x18;
        /// <summary>The closing wait: Confirm ends the results, or opens the equipment exchange when the gear is full.</summary>
        internal const uint SpoilsState = 0x1a;

        /// <summary>
        /// Whether auto battle taps Confirm in results state <paramref name="state"/>: only where the game's controller
        /// reads it to go on, and never where it would answer for the player. The controller reads Confirm nowhere else
        /// before the close (0xb and 0x17 step on to 0xc and 0x18 in the same call, so a snapshot never shows them), and
        /// the equipment exchange (0x1c-0x2b) is the player's. With the equipment full (<paramref name="gearFull"/>: the
        /// spoils do not fit) the closing wait's Confirm opens that exchange, so from the gil count on nothing is tapped.
        /// </summary>
        internal static bool Taps(uint state, bool gearFull) => state switch
        {
            ApCountState or ApPageState or GilPanelState => true,
            GilCountState or SpoilsState => !gearFull,
            _ => false,
        };

        /// <summary>
        /// True while a script page is up: a message window opening, open, or open with its text shown (state 1, 2 or
        /// 4; one that is closing, 3, is on its way out). The game's message windows read Confirm themselves (a page
        /// turned, a choice taken), so while one shows, over the results or under them, the results' seam sends no tap at
        /// all: neither this skip's nor B402's empty results' (lane B411 review). The results' own controller has no
        /// yes/no and no page of the story's; this is what keeps a Confirm meant for it from reaching one that is up for
        /// any other reason. Allocates nothing.
        /// </summary>
        internal static bool PageOpen(System.Collections.Generic.List<Message> messages)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                ushort state = messages[i].State;
                if (state == 1 || state == 2 || state == 4) return true;
            }
            return false;
        }
    }
}
