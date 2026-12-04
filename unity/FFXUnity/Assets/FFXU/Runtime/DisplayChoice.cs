// How a run picks its window: the command line wins for that run and is never written back over the saved choice.
// Width/Height 0 and WindowMode/Monitor -1 mean Current: leave whatever the window opened at.
using System;
using System.Globalization;

namespace FFXU.Runtime
{
    internal readonly struct DisplayChoice
    {
        // WindowMode matches OptionsPanel: 0 borderless, 1 windowed, 2 exclusive. -1 is Current.
        internal readonly int Width, Height, WindowMode, Monitor;
        internal readonly bool SizeFromCommandLine, ModeFromCommandLine, MonitorFromCommandLine;

        internal DisplayChoice(int width, int height, int windowMode, int monitor, bool sizeFromCommandLine,
            bool modeFromCommandLine, bool monitorFromCommandLine)
        {
            Width = width;
            Height = height;
            WindowMode = windowMode;
            Monitor = monitor;
            SizeFromCommandLine = sizeFromCommandLine;
            ModeFromCommandLine = modeFromCommandLine;
            MonitorFromCommandLine = monitorFromCommandLine;
        }

        internal bool ForcesSize => Width >= 320 && Height >= 240;
        internal bool ForcesMode => WindowMode >= 0;
        internal bool ForcesMonitor => Monitor >= 0;
        internal bool AnyFromCommandLine => SizeFromCommandLine || ModeFromCommandLine || MonitorFromCommandLine;

        internal static DisplayChoice FromSaved(int width, int height, int windowMode, int monitor) =>
            new DisplayChoice(width, height, windowMode, monitor, false, false, false);

        /// <summary>
        /// The size, mode and monitor this run uses. A command-line value replaces the saved one for the run only.
        /// Unity's <c>-screen-width</c>, <c>-screen-height</c>, <c>-screen-fullscreen</c> and <c>-monitor</c>, and
        /// FFXU's <c>--width=</c>, <c>--height=</c>, <c>--fullscreen=</c>, <c>--window-mode=</c> and <c>--monitor=</c>.
        /// The last of each wins. A size outside 320×240..16384×16384 is ignored.
        /// </summary>
        internal static DisplayChoice Resolve(int savedWidth, int savedHeight, int savedMode, int savedMonitor, string[] args)
        {
            int? width = null, height = null, mode = null, monitor = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (Take(args, ref i, "-screen-width", out int w)) width = Size(w) ?? width;
                    else if (Take(args, ref i, "-screen-height", out int h)) height = Size(h) ?? height;
                    else if (Take(args, ref i, "-screen-fullscreen", out int f) && f is 0 or 1) mode = f == 0 ? 1 : 0;
                    else if (Take(args, ref i, "-monitor", out int m)) monitor = MonitorOf(m) ?? monitor;
                    else if (Pref(a, "--width=", out int pw)) width = Size(pw) ?? width;
                    else if (Pref(a, "--height=", out int ph)) height = Size(ph) ?? height;
                    else if (Pref(a, "--monitor=", out int pm)) monitor = MonitorOf(pm) ?? monitor;
                    else if (a.StartsWith("--window-mode=", StringComparison.Ordinal) && ModeOf(a.Substring("--window-mode=".Length)) is { } wm)
                        mode = wm;
                    else if (a.StartsWith("--fullscreen=", StringComparison.Ordinal) && FullOf(a.Substring("--fullscreen=".Length)) is { } fs)
                        mode = fs;
                }
            }
            return new DisplayChoice(width ?? savedWidth, height ?? savedHeight, mode ?? savedMode, monitor ?? savedMonitor,
                width.HasValue || height.HasValue, mode.HasValue, monitor.HasValue);
        }

        private static int? Size(int value) => value is >= 320 and <= 16384 ? value : null;
        private static int? MonitorOf(int value) => value is >= -1 and <= 63 ? value : null;

        private static bool Take(string[] args, ref int i, string flag, out int value)
        {
            value = 0;
            if (!string.Equals(args[i], flag, StringComparison.Ordinal) || i + 1 >= args.Length) return false;
            if (!int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return false;
            i++;
            return true;
        }

        private static bool Pref(string arg, string prefix, out int value)
        {
            value = 0;
            return arg.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(arg.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static int? ModeOf(string text) => text.ToLowerInvariant() switch
        {
            "windowed" or "window" => 1,
            "borderless" => 0,
            "fullscreen" or "exclusive" => 2,
            "current" => -1,
            _ => null,
        };

        private static int? FullOf(string text) => text.ToLowerInvariant() switch
        {
            "0" or "off" or "false" => 1,
            "1" or "on" or "true" => 0,
            _ => null,
        };
    }
}
