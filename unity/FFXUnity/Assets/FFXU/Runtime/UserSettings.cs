// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/UserSettings.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: boot-time command-line subset; persistence belongs to the launcher.
using System.Globalization;

namespace FFXU.Runtime
{
    public sealed class UserSettings
    {
        public static UserSettings Current { get; } = new();
        public double Speed { get; } = double.TryParse(GameSettings.Arg("speed"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var speed) && !double.IsNaN(speed) && !double.IsInfinity(speed) ? speed : 1;
        // lane B12 (map): the minimap's settings (on or off, size, opacity, rotation, markers), for the Interface page
        public RoomMap.MapSettings Minimap = new();
    }
}
