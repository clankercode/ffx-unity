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

        public void Clamp()
        {
            Size = float.IsNaN(Size) ? DefaultSize : Mathf.Clamp(Size, MinSize, MaxSize);
            Opacity = float.IsNaN(Opacity) ? 1 : Mathf.Clamp(Opacity, .35f, 1);
        }

        /// <summary>These settings with the run's command-line overrides.</summary>
        public MapSettings WithOverrides(Func<string, string?> arg)
        {
            var run = (MapSettings)MemberwiseClone();
            run.Enabled = Switch(arg("minimap"), Enabled);
            run.Markers = Switch(arg("minimap-markers"), Markers);
            if (float.TryParse(arg("minimap-size"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float size)) run.Size = size;
            if (float.TryParse(arg("minimap-opacity"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float opacity)) run.Opacity = opacity;
            string? rotation = arg("minimap-rotation");
            if (rotation == "heading") run.HeadingUp = true;
            else if (rotation == "fixed" || rotation == "north") run.HeadingUp = false;
            run.Clamp();
            return run;
        }

        private static bool Switch(string? value, bool fallback) => value switch
        {
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => fallback
        };
    }
}
