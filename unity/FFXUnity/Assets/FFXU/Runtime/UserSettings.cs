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

        // Lane R1 (fx-remaster): recreated effects. "Effects: Classic / Remastered" (false: every effect the classic
        // way), then one switch per recreated effect. Read every frame, so a menu can flip them while playing.
        // Command line: --fx-remaster=false, --fx-pyreflies=false, --fx-footsteps=false.
        public bool RemasteredEffects = FxSwitch("fx-remaster"), RemasteredPyreflies = FxSwitch("fx-pyreflies"), RemasteredFootsteps = FxSwitch("fx-footsteps");
        private static bool FxSwitch(string name) => !bool.TryParse(GameSettings.Arg(name), out bool on) || on;

        // lane B12 (map): the minimap's settings (on or off, size, opacity, rotation, markers), for the Interface page
        public RoomMap.MapSettings Minimap = new();
    }
}
