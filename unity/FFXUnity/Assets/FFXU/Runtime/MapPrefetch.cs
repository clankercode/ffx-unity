// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/MapPrefetch.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: bounded native archive lookahead.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    internal sealed class MapPrefetch
    {
        private long _next;
        private string _level = "";
        internal static bool IsMapLevel(string level) => level.StartsWith("/map/", StringComparison.Ordinal)
            || level.StartsWith("/btlmap/", StringComparison.Ordinal);
        internal void Tick(ClassicLibrary library, FfxGame game, Snapshot s, string shown)
        {
            if (s.World.Level != shown || !s.World.PlayerControl || Time.frameCount < _next) return;
            _next = Time.frameCount + 90;
            if (s.World.Level == _level) return;
            if (game.MapExits(s.World.Map) is not { } exits) return;
            _level = s.World.Level;
            int n = 0;
            foreach (var level in exits.Levels)
                if (IsMapLevel(level) && level != shown && n++ < 3) library.Path("map", level, quiet: true);
            if (game.EncounterMaps() is { } encounters)
            {
                n = 0;
                foreach (var entry in encounters.Groups)
                    if (IsMapLevel(entry.Level) && n++ < 2) library.Path("map", entry.Level, quiet: true);
            }
        }
    }
}
