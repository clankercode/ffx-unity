#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// The minimap's settings (a field of <see cref="UserSettings"/>, for the Interface page). Each can be set
    /// for one run on the command line: <c>--minimap=on|off</c>, <c>--minimap-size=</c>, <c>--minimap-opacity=</c>,
    /// <c>--minimap-rotation=heading|fixed</c>, <c>--minimap-markers=on|off</c>.
    /// </summary>
    [Serializable]
    public sealed class MapSettings
    {
        public const float MinSize = 120, MaxSize = 260, DefaultSize = 176;
        /// <summary>The minimap is shown in the field.</summary>
        public bool Enabled = true;
        /// <summary>Its diameter in the UI's units (the UI is 720 units high).</summary>
        public float Size = DefaultSize;
        public float Opacity = 1f;
        /// <summary>Where the game's camera looks is up; off keeps the map's own orientation.</summary>
        public bool HeadingUp = true;
        /// <summary>People, save spheres, chests and exits; the player is always marked.</summary>
        public bool Markers = true;
        /// <summary>
        /// Lane B371 (map-fog): hide unrevealed areas of rooms whose guide keeps fog of war
        /// (Sin - Sea of Sorrow, Sin - City of Dying Dreams, Omega Ruins). Default on.
        /// </summary>
        public bool FogOfWar = true;
        /// <summary>
        /// Lane B593 (map-fog-strength): how strongly the fog hides unexplored ground's layout, 0..1. 0 is B539's
        /// look (unexplored ground drawn as lit relief under the ground mist); 1 lays one xz haze over it that hides
        /// corridors, ledges and cliffs from every angle. Default 1. No Options row: a half veil still drew the
        /// room's outline (B593 census), so only the full veil ships; the field and <c>--minimap-fog-strength=</c>
        /// stay for checks.
        /// </summary>
        public float FogStrength = DefaultFogStrength;
        public const float DefaultFogStrength = 1f;
        /// <summary>
        /// Lane B96: show the map number and short level name beside the room map's place name.
        /// -1 = default (on when F12 developer tools are available, off in release builds), 0 = off, 1 = on.
        /// </summary>
        public int RoomNumber = -1;

        /// <summary>Whether the room number should show beside the room map's place name.</summary>
        public bool ShowsRoomNumber(bool devTools) => RoomNumber < 0 ? devTools : RoomNumber > 0;

        public void Clamp()
        {
            Size = float.IsNaN(Size) ? DefaultSize : Mathf.Clamp(Size, MinSize, MaxSize);
            Opacity = float.IsNaN(Opacity) ? 1 : Mathf.Clamp(Opacity, .35f, 1);
            RoomNumber = Mathf.Clamp(RoomNumber, -1, 1);
            FogStrength = ClampFogStrength(FogStrength);
        }

        /// <summary>Lane B593: a fog strength from settings or the command line, in 0..1 (NaN = the default).</summary>
        public static float ClampFogStrength(float strength) => float.IsNaN(strength) ? DefaultFogStrength : Mathf.Clamp01(strength);

        /// <summary>Lane B593: <c>--minimap-fog-strength=S</c> parsed (invariant culture), or null when absent or unreadable.</summary>
        public static float? ParseFogStrength(string? value)
            => float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s)
                ? ClampFogStrength(s) : (float?)null;

        /// <summary>These settings with the run's command-line overrides.</summary>
        public MapSettings WithOverrides(Func<string, string?> arg)
        {
            var run = (MapSettings)MemberwiseClone();
            run.Enabled = Switch(arg("minimap"), Enabled);
            run.Markers = Switch(arg("minimap-markers"), Markers);
            run.FogOfWar = Switch(arg("minimap-fog"), FogOfWar);
            if (ParseFogStrength(arg("minimap-fog-strength")) is float strength) run.FogStrength = strength;
            if (float.TryParse(arg("minimap-size"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float size)) run.Size = size;
            if (float.TryParse(arg("minimap-opacity"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float opacity)) run.Opacity = opacity;
            string? rotation = arg("minimap-rotation");
            if (rotation == "heading") run.HeadingUp = true;
            else if (rotation == "fixed" || rotation == "north") run.HeadingUp = false;
            if (ParseSwitch(arg("minimap-room-number")) is bool roomNumber) run.RoomNumber = roomNumber ? 1 : 0;
            run.Clamp();
            return run;
        }

        public static bool? ParseSwitch(string? value) => value switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null
        };

        private static bool Switch(string? value, bool fallback) => ParseSwitch(value) ?? fallback;
    }
}
