// FFXU (lane B463b, airship-map-design, seam 4): which screen the airship's destination list gets. Settings › Interface ›
// "Airship map": the game's own list (Game), or FFXU's board over the game's 3D world map in the Glass look (the
// default) or the Minimal look. The board host runs for Glass and Minimal; the design lane's screen (Runtime/AirshipMap/
// Look) draws whichever look is picked, and its in-screen V switch writes the same setting. Command line:
// --airship-map=game|glass|minimal (wins over the saved choice for the run). Self-ending runs (self-tests, benches,
// shots) keep the game's list unless --airship-map-board or --airship-map asks for the board, so no existing self-test
// meets a screen it does not expect.
#nullable enable
using System;

namespace FFXU.Runtime.AirshipMap
{
    public enum AirshipMapChoiceKind
    {
        /// <summary>The game's own destination list, untouched.</summary>
        Game = 0,
        /// <summary>FFXU's board in the FFX menu glass look (brass trim).</summary>
        Glass = 1,
        /// <summary>FFXU's board in the minimal look (bare names).</summary>
        Minimal = 2,
    }

    public static class AirshipMapChoice
    {
        /// <summary>The Settings row's buttons, in <see cref="AirshipMapChoiceKind"/> order.</summary>
        public static readonly string[] Labels = { "The game's", "Glass", "Minimal" };

        internal const string ArgName = "airship-map";

        /// <summary>A saved or typed value clamped to a known look (anything else: <see cref="AirshipMapChoiceKind.Glass"/>).</summary>
        public static AirshipMapChoiceKind Clamp(int value) =>
            value >= (int)AirshipMapChoiceKind.Game && value <= (int)AirshipMapChoiceKind.Minimal
                ? (AirshipMapChoiceKind)value : AirshipMapChoiceKind.Glass;

        /// <summary><c>--airship-map=</c>'s value: game|off|classic, glass, minimal|readout (any case). Null: absent or
        /// unknown.</summary>
        public static AirshipMapChoiceKind? Parse(string? value)
        {
            switch (value?.Trim().ToLowerInvariant())
            {
                case "game": case "off": case "classic": return AirshipMapChoiceKind.Game;
                case "glass": return AirshipMapChoiceKind.Glass;
                case "minimal": case "readout": return AirshipMapChoiceKind.Minimal;
                default: return null;
            }
        }

        /// <summary>
        /// Whether the board's host is made at start: <c>--airship-map=</c> (<paramref name="arg"/>) decides when given
        /// (the game's list: no host); <c>--airship-map-board</c> (<paramref name="boardFlag"/>) makes it; a self-ending
        /// run (<paramref name="selfEnding"/>: self-tests, benches, shots) otherwise keeps the game's list as it always
        /// had; a player's run makes it, and the setting decides each time the list opens (<see cref="BoardWanted"/>).
        /// </summary>
        public static bool HostInstalls(string? arg, bool boardFlag, bool selfEnding)
        {
            if (Parse(arg) is { } typed) return typed != AirshipMapChoiceKind.Game;
            return boardFlag || !selfEnding;
        }

        /// <summary>Whether the board takes the game's list now: <c>--airship-map=</c> first, then
        /// <c>--airship-map-board</c> (always), else the player's setting (<paramref name="saved"/>), and only when the
        /// design lane's screen is there (<paramref name="designScreen"/>): without it a player keeps the game's list
        /// (the core's own view is for its self-test and previews).</summary>
        public static bool BoardWanted(string? arg, bool boardFlag, int saved, bool designScreen)
        {
            if (Parse(arg) is { } typed) return typed != AirshipMapChoiceKind.Game;
            if (boardFlag) return true;
            return designScreen && Clamp(saved) != AirshipMapChoiceKind.Game;
        }

        /// <summary>The look this run shows: the command line's, else the saved one.</summary>
        public static AirshipMapChoiceKind Effective(string? arg, int saved) => Parse(arg) ?? Clamp(saved);

        /// <summary>This run's <c>--airship-map=</c> value (read once: the board asks every frame).</summary>
        internal static readonly string? RunArg = GameSettings.Arg(ArgName);

        /// <summary>This run's <c>--airship-map-board</c>.</summary>
        internal static readonly bool RunBoardFlag = GameSettings.Flag("airship-map-board");

        /// <summary>Whether <c>--airship-map=</c> pins this run's look (the Settings row is read-only then).</summary>
        public static bool Pinned => Parse(RunArg) != null;

        /// <summary>This run's look (command line, else Settings).</summary>
        public static AirshipMapChoiceKind Current => Effective(RunArg, UserSettings.Current.AirshipMapScreen);

        /// <summary>Raised when the look is changed in Settings or by the screen's own switch (the screen follows it).</summary>
        public static event Action<AirshipMapChoiceKind>? Changed;

        /// <summary>
        /// Keeps <paramref name="look"/> as the player's pick (saved with the settings) and tells the screen. Game is
        /// kept too: the board then stops at the next NavMap open (the host reads the setting when the list opens).
        /// Does nothing while the command line pins the look.
        /// </summary>
        public static void Set(AirshipMapChoiceKind look, bool save = true)
        {
            if (Pinned) return;
            var s = UserSettings.Current;
            if (s.AirshipMapScreen == (int)look) return;
            s.AirshipMapScreen = (int)look;
            if (save)
            {
                try { s.Save(Paths.Data); }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
                { UnityEngine.Debug.LogWarning($"ffx: could not save settings ({e.GetType().Name})"); }
            }
            Changed?.Invoke(look);
        }

        /// <summary>The Settings row changed the look (the menu saves the settings itself).</summary>
        internal static void FromSettings(AirshipMapChoiceKind look) => Changed?.Invoke(look);
    }
}
