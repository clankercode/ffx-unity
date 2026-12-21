// FFXU (lane B586, airship-glass-mouse): the one shared sort-order list for every UI Toolkit PanelSettings in the
// project. Higher numbers paint on top of lower ones (and take pointer hits first). Keeping every document's order
// here prevents one screen from accidentally painting over plugin windows, toasts, the bug report or the FPS HUD.
#nullable enable

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Ascending <see cref="UnityEngine.UIElements.PanelSettings.sortingOrder"/> for every UI Toolkit document FFXU
    /// creates at run time.
    /// </summary>
    internal static class PanelSortOrder
    {
        /// <summary>Our airship destination screen (Glass / Minimal) over the 3D world map, under plugin windows
        /// (<see cref="ModPanels"/> and <see cref="GameUi"/>'s mod windows), toasts, the bug report and the FPS HUD.</summary>
        internal const int AirshipScreen = 4;

        /// <summary>Lua mods' overlay text panels (<c>ModPanels</c>): over the world and the airship screen, under
        /// FFXU's game UI and menus.</summary>
        internal const int ModPanels = 5;

        /// <summary>FMV movie playback (<c>MovieView</c>): over the 3D world, under subtitles, skip button and menus.</summary>
        internal const int Movie = 5;

        /// <summary>Skip FMV / Skip Cutscene hover buttons: over <see cref="Movie"/>, under <see cref="GameUi"/>.</summary>
        internal const int SkipButton = 7;

        /// <summary>Main UI document (<c>Ui</c>): game HUD/menus, mod plugin windows (<c>ModWindows</c>), Esc menu,
        /// save screens, toasts and the bug report window.</summary>
        internal const int GameUi = 10;

        /// <summary>Skip Tutorial button: over <see cref="GameUi"/> (field menu tutorial pages).</summary>
        internal const int SkipTutorial = 11;

        /// <summary>Compact FPS HUD card (<c>FpsHud</c>).</summary>
        internal const int FpsHud = 40;

        /// <summary>Frame-time overlay (<c>FpsOverlay</c>).</summary>
        internal const int FpsOverlay = 41;

        /// <summary>Developer overlays (<c>StateOverlay</c>, <c>FrameTelemetryView</c>).</summary>
        internal const int DevOverlay = 42;

        /// <summary>Startup / room-load curtain (<c>LoadingScreen</c>): over game UI and developer overlays, under
        /// the first-run welcome flow.</summary>
        internal const int LoadingScreen = 70;

        /// <summary>First-run setup / welcome flow (<c>SetupFlow</c>).</summary>
        internal const int SetupFlow = 80;

        /// <summary>Standalone save-page preview fixture (<c>SavePagePreview</c>).</summary>
        internal const int SavePagePreview = 100;
    }
}
