// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/GameSettings.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: only boot flags, from the standalone player's arguments.
#nullable enable
using System;
using System.Globalization;

namespace FFXU.Runtime
{
    public static class GameSettings
    {
        private static readonly string[] Args = Environment.GetCommandLineArgs();
        public static string? Arg(string name)
        {
            string prefix = "--" + name + "=";
            for (int i = Args.Length - 1; i > 0; i--)
                if (Args[i].StartsWith(prefix, StringComparison.Ordinal)) return Args[i].Substring(prefix.Length);
            return null;
        }
        public static bool Flag(string name) => Array.IndexOf(Args, "--" + name) >= 0;
        public static int Int(string name, int fallback) => int.TryParse(Arg(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
}
