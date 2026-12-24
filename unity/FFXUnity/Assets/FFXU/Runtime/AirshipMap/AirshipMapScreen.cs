// FFXU (lane B463b, airship-map-design): the board screen seam. The board host (AirshipMapBoardHost) runs the airship's
// destination screen as an IAirshipMapScreen: the core's own AirshipMapView, or what the design lane
// (Runtime/AirshipMap/Look) gives through AirshipMapScreens.Factory. The core's files do not name the look's screen.
#nullable enable
using System;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>
    /// The airship destination screen the board host runs over the game's NavMap (map 382). The core's
    /// <see cref="AirshipMapView"/> is one; the design lane may give another through <see cref="AirshipMapScreens"/>.
    /// </summary>
    public interface IAirshipMapScreen
    {
        /// <summary>True while the screen is open.</summary>
        bool IsOpen { get; }
        /// <summary>Opens over the running game with live data. False when it could not (its stage was not built).</summary>
        bool OpenLive();
        /// <summary>Closes it.</summary>
        void Close();
        /// <summary>
        /// The world shown: null until the screen has opened. Its places are what <see cref="PlaceConfirmed"/>'s index
        /// names.
        /// </summary>
        AirshipMapWorld? World { get; }
        /// <summary>Raised when the player confirms a place (index into <see cref="AirshipMapWorld.Places"/>).</summary>
        event Action<int>? PlaceConfirmed;
        /// <summary>
        /// Lane menu-instant-select: puts the screen's cursor on place <paramref name="index"/> (into
        /// <see cref="AirshipMapWorld.Places"/>) in one step, without a cursor sound; a choice not flown yet is let go.
        /// False when it cannot now (shut, a pick in flight, no such place).
        /// </summary>
        bool SelectPlace(int index);
        /// <summary>
        /// Called when the player backs out of the open screen. Null: the screen closes itself (previews, the self-test).
        /// The board host sets it, so backing out goes through the game's own Cancel.
        /// </summary>
        Action? CancelRequested { get; set; }
    }

    /// <summary>
    /// Where the board host gets its screen. <see cref="Factory"/> is asked every frame the host ticks, so it must not
    /// allocate; null, or a null answer, means the core's <see cref="AirshipMapView"/>. The design lane sets it.
    /// </summary>
    public static class AirshipMapScreens
    {
        /// <summary>Makes the screen to run, or answers null for the core's view.</summary>
        public static Func<IAirshipMapScreen?>? Factory;
    }
}
